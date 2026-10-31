using DmOrder.Api.Common;
using DmOrder.Application.Features.Billing;

namespace DmOrder.Api.Endpoints;

/// <summary>
/// Where a seller stands commercially.
///
/// Free, and deliberately *not* behind the order-management paywall: someone locked out has to be
/// able to read why. Putting this behind the same filter would leave them staring at a 402 with no
/// explanation.
/// </summary>
public static class SubscriptionEndpoints
{
    public static RouteGroupBuilder MapSellerSubscriptionEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/subscription", async (
                GetSubscriptionHandler handler,
                CancellationToken cancellationToken) =>
            {
                var subscription = await handler.HandleAsync(cancellationToken);

                // 204 rather than 404: a seller with no store yet is a normal state on the way to
                // having one, not a missing resource.
                return subscription is null ? Results.NoContent() : Results.Ok(subscription);
            })
            .WithName("GetSubscription")
            .WithSummary(
                "The store's plan, trial state and product allowance. Carries no prices - pricing is not set.");

        group.MapPost("/subscription/upgrade-request", async (
                PlanUpgradeRequest request,
                RequestPlanUpgradeHandler handler,
                CancellationToken cancellationToken) =>
            {
                await handler.HandleAsync(request, cancellationToken);
                return Results.Accepted();
            })
            .WithValidation<PlanUpgradeRequest>()
            // Same limiter as the AI draft: it sends mail from our domain, and an unbounded one is
            // how a sending reputation is lost.
            .RequireRateLimiting(RateLimitPolicies.AiDrafting)
            .WithName("RequestPlanUpgrade")
            .WithSummary(
                "Ask to move onto the paid plan while no payment provider is configured. "
                + "Emails the platform; creates no subscription.");

        return group;
    }
}
