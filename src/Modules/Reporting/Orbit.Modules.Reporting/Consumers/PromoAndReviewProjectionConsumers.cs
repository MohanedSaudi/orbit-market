using System.Diagnostics;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Reporting.Projections;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;

namespace Orbit.Modules.Reporting.Consumers;

internal sealed class OnCouponRedeemedHandler(DailyPromoRedemptionProjection promoProjection)
    : IIntegrationEventHandler<CouponRedeemedIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<CouponRedeemedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.project.coupon_redeemed");
        activity?.SetTag("orbit.event_id", context.EventId);

        CouponRedeemedIntegrationEvent msg = context.Message;
        await promoProjection.ApplyCouponRedeemedAsync(
            msg.OccurredAt,
            msg.StoreId,
            msg.CouponCode,
            msg.CurrencyCode,
            msg.DiscountAmountMinorUnits,
            context.EventType,
            cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class OnReviewPublishedHandler(DailyReviewSummaryProjection reviewProjection)
    : IIntegrationEventHandler<ReviewPublishedIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<ReviewPublishedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.project.review_published");
        activity?.SetTag("orbit.event_id", context.EventId);

        ReviewPublishedIntegrationEvent msg = context.Message;
        await reviewProjection.ApplyReviewPublishedAsync(
            msg.OccurredAt,
            msg.StoreId,
            msg.Rating,
            context.EventType,
            cancellationToken).ConfigureAwait(false);
    }
}
