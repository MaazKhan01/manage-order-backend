using System.Net;
using System.Net.Http.Json;
using Shouldly;

namespace DmOrder.Api.IntegrationTests.Billing;

/// <summary>
/// Asking to move onto the paid plan while there is no way to take the money.
///
/// The property that matters most is where this endpoint is *not*: behind the order-management
/// paywall. The sellers most likely to use it are the ones whose trial has run out, and putting the
/// upgrade request behind the thing they are trying to buy would be a closed loop.
/// </summary>
public sealed class PlanUpgradeRequestTests(ApiFactory factory) : IntegrationTestBase(factory)
{
    private const string Route = "/api/v1/seller/subscription/upgrade-request";

    private static object Valid(string? note = "Ready to start.") => new
    {
        phone = "+923001234567",
        preferredContact = "WhatsApp",
        note,
    };

    [Fact]
    public async Task Requesting_an_upgrade_requires_authentication()
    {
        (await Client.PostAsJsonAsync(Route, Valid())).StatusCode
            .ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task With_no_email_provider_configured_it_reports_itself_unavailable()
    {
        var client = await SetUpSellerAsync();

        var response = await client.PostAsJsonAsync(Route, Valid());

        // 503 rather than a silent 202: a seller who thinks they have asked to pay, and has not,
        // is worse off than one told to get in touch another way.
        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task It_is_not_behind_the_order_management_paywall()
    {
        var client = await SetUpSellerAsync();

        var response = await client.PostAsJsonAsync(Route, Valid());

        // Whatever else happens, it must never be the 402 that means "pay first" - that would ask a
        // seller to buy the plan in order to ask to buy the plan.
        response.StatusCode.ShouldNotBe(HttpStatusCode.PaymentRequired);
    }

    [Theory]
    [InlineData("", "WhatsApp")]
    [InlineData("not-a-phone", "WhatsApp")]
    [InlineData("+923001234567", "")]
    [InlineData("+923001234567", "Carrier pigeon")]
    public async Task A_malformed_request_is_rejected(string phone, string preferredContact)
    {
        var client = await SetUpSellerAsync();

        var response = await client.PostAsJsonAsync(
            Route,
            new { phone, preferredContact, note = (string?)null });

        // The contact method is checked against the server's own list, so a client cannot widen it.
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_seller_with_no_store_cannot_request_one()
    {
        var seller = await RegisterSellerAsync("upgrade-no-store@example.com");
        var client = CreateAuthenticatedClient(seller.AccessToken);

        var response = await client.PostAsJsonAsync(Route, Valid());

        response.StatusCode.ShouldBeOneOf(HttpStatusCode.NotFound, HttpStatusCode.Forbidden);
    }

    private async Task<HttpClient> SetUpSellerAsync(
        string email = "upgrade@example.com",
        string slug = "upgrade-store")
    {
        var seller = await RegisterSellerAsync(email);
        var client = CreateAuthenticatedClient(seller.AccessToken);

        (await client.PostAsJsonAsync(
            "/api/v1/seller/store",
            new { name = "Upgrade Store", slug, currency = "PKR" })).EnsureSuccessStatusCode();

        return client;
    }
}
