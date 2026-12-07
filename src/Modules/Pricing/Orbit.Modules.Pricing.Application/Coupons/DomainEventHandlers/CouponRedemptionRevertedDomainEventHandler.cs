using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Domain.Coupons.Events;

namespace Orbit.Modules.Pricing.Application.Coupons.DomainEventHandlers;

internal sealed class CouponRedemptionRevertedDomainEventHandler(
    IPricingOutbox outbox) : INotificationHandler<DomainEventNotification<CouponRedemptionRevertedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<CouponRedemptionRevertedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        CouponRedemptionRevertedDomainEvent e = notification.DomainEvent;
        CouponRedemptionRevertedIntegrationEvent integrationEvent = new(
            e.EventId,
            e.OccurredAt,
            e.RedemptionId.Value,
            e.CouponId.Value,
            e.StoreId,
            e.CouponCode,
            e.BuyerId,
            e.OrderGroupId,
            e.DiscountAmount.MinorUnits,
            e.DiscountAmount.Currency.Code,
            e.Reason);

        return outbox.EnqueueAsync(
            e.EventId,
            PricingEventTypes.CouponRedemptionReverted,
            e.Version,
            e.OccurredAt,
            e.RedemptionId.Value.ToString("D"),
            aggregateVersion: 2,
            integrationEvent,
            cancellationToken);
    }
}
