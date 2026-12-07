using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Domain.Coupons.Events;

namespace Orbit.Modules.Pricing.Application.Coupons.DomainEventHandlers;

internal sealed class CouponRedeemedDomainEventHandler(
    IPricingOutbox outbox) : INotificationHandler<DomainEventNotification<CouponRedeemedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<CouponRedeemedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        CouponRedeemedDomainEvent e = notification.DomainEvent;
        CouponRedeemedIntegrationEvent integrationEvent = new(
            e.EventId,
            e.OccurredAt,
            e.RedemptionId.Value,
            e.CouponId.Value,
            e.StoreId,
            e.CouponCode,
            e.BuyerId,
            e.OrderGroupId,
            e.DiscountAmount.MinorUnits,
            e.DiscountAmount.Currency.Code);

        return outbox.EnqueueAsync(
            e.EventId,
            PricingEventTypes.CouponRedeemed,
            e.Version,
            e.OccurredAt,
            e.RedemptionId.Value.ToString("D"),
            aggregateVersion: 1,
            integrationEvent,
            cancellationToken);
    }
}
