using System.Net;
using DmOrder.Application.Common.Interfaces;
using DmOrder.Application.Common.Models;
using DmOrder.Application.Features.Catalogue;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DmOrder.Application.Features.Billing;

/// <summary>
/// A seller asking to move onto the paid plan, while there is no way to take their money.
///
/// This is openly a stopgap. No payment provider is configured, so the honest alternative to "no
/// button at all" is a button that starts a conversation - and a seller who wants to pay is the
/// last person who should be met with silence.
///
/// It replaces nothing: when a provider is wired up, this endpoint and its form come out, and the
/// subscription moves through <see cref="IPaymentProvider"/> as it was always meant to.
/// </summary>
public sealed record PlanUpgradeRequest(string Phone, string PreferredContact, string? Note);

public sealed class PlanUpgradeValidator : AbstractValidator<PlanUpgradeRequest>
{
    /// <summary>What the form offers. Validated server-side so the list cannot be widened by a client.</summary>
    public static readonly string[] ContactMethods = ["WhatsApp", "Phone call", "Email"];

    public PlanUpgradeValidator(IPhoneNumbers phones)
    {
        RuleFor(x => x.Phone)
            .NotEmpty().WithMessage("A number we can reach you on.")
            .MaximumLength(32)
            .Must(phone => phones.Parse(phone).IsValid)
            .WithMessage("Enter a valid phone number, including the country code.");

        RuleFor(x => x.PreferredContact)
            .NotEmpty()
            .Must(ContactMethods.Contains)
            .WithMessage("Choose how you would like us to get in touch.");

        RuleFor(x => x.Note).MaximumLength(1000);
    }
}

public sealed class RequestPlanUpgradeHandler(
    IAppDbContext db,
    ICurrentUser currentUser,
    IEmailSender email,
    IOptions<PlatformBrandingOptions> branding,
    ILogger<RequestPlanUpgradeHandler> logger)
{
    public async Task HandleAsync(PlanUpgradeRequest request, CancellationToken cancellationToken)
    {
        // Store first, then configuration - the same order as the other handler that depends on an
        // optional provider. Whether the caller has a store is a question about them; whether email
        // is switched on is a question about the deployment, and answering the second one first
        // tells someone with no store more about the system than their request earned.
        var storeId = await StoreScope.RequireStoreIdAsync(db, currentUser, cancellationToken);

        if (!email.IsConfigured) throw new EmailSenderNotConfiguredException();

        var store = await db.Stores
            .AsNoTracking()
            .Where(s => s.Id == storeId)
            .Select(s => new { s.Name, s.Slug, s.Currency, s.Country })
            .FirstAsync(cancellationToken);

        var brand = branding.Value;

        /*
         * Sent to the platform's own support address, which is us.
         *
         * Everything identifying the seller is read from the authenticated session and the database,
         * never from the form. Otherwise this becomes a way to send mail from our domain claiming to
         * be somebody else - the form supplies a phone number, a preference and a note, and nothing
         * that says who is asking.
         */
        await email.SendAsync(
            new EmailMessage(
                brand.SupportEmail,
                brand.ProjectName,
                $"Upgrade request: {store.Name}",
                HtmlBody(store.Name, store.Slug, store.Currency, store.Country, request),
                TextBody(store.Name, store.Slug, store.Currency, store.Country, request)),
            cancellationToken);

        // The seller's phone and note are not logged - they are personal details, and the mail
        // already carries them to the only place they are needed.
        logger.LogInformation("Upgrade request sent for store {StoreId}.", storeId);
    }

    private string SellerEmail() => currentUser.Email ?? "(unknown)";

    private string HtmlBody(
        string storeName,
        string slug,
        string currency,
        string? country,
        PlanUpgradeRequest request)
    {
        string Row(string label, string? value) =>
            $"<tr><td style=\"padding:4px 12px 4px 0\"><strong>{WebUtility.HtmlEncode(label)}</strong></td>"
            + $"<td style=\"padding:4px 0\">{WebUtility.HtmlEncode(value ?? "-")}</td></tr>";

        return $"""
            <p>A seller has asked to move onto the paid plan.</p>
            <table>
              {Row("Store", storeName)}
              {Row("Address", $"/{slug}")}
              {Row("Account", SellerEmail())}
              {Row("Phone", request.Phone)}
              {Row("Prefers", request.PreferredContact)}
              {Row("Currency", currency)}
              {Row("Country", country)}
            </table>
            <p><strong>Note</strong><br>{WebUtility.HtmlEncode(request.Note ?? "(none)")}</p>
            """;
    }

    private string TextBody(
        string storeName,
        string slug,
        string currency,
        string? country,
        PlanUpgradeRequest request) =>
        $"""
        A seller has asked to move onto the paid plan.

        Store:    {storeName}
        Address:  /{slug}
        Account:  {SellerEmail()}
        Phone:    {request.Phone}
        Prefers:  {request.PreferredContact}
        Currency: {currency}
        Country:  {country ?? "-"}

        Note:
        {request.Note ?? "(none)"}
        """;
}
