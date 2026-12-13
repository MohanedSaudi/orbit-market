using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Domain.Checkout.Events;
using Orbit.Modules.Ordering.Domain.Orders.Events;
using Orbit.Modules.Ordering.Domain.Returns.Events;

namespace Orbit.Modules.Ordering.Infrastructure.Messaging;

internal sealed class OrderingOutboxEventMapper : IOutboxEventMapper
{
    public OutboxEventDescriptor? Map(IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);

        return domainEvent switch
        {
            CheckoutStartedDomainEvent e => OutboxEventDescriptor.Create(
                OrderingEventTypes.CheckoutStarted,
                new CheckoutStartedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.OrderGroupId.Value,
                    e.BuyerId,
                    e.CartId.Value,
                    e.ExpiresAt),
                e.Version),

            OrderGroupPlacedDomainEvent e => OutboxEventDescriptor.Create(
                OrderingEventTypes.OrderGroupPlaced,
                new OrderGroupPlacedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.OrderGroupId.Value,
                    e.BuyerId,
                    e.PaymentIntentId,
                    e.CouponCode,
                    e.GrandTotal.MinorUnits,
                    e.GrandTotal.Currency.Code,
                    e.ReservationIds,
                    [.. e.SubOrderIds.Select(id => id.Value)],
                    e.AppliedCouponId,
                    e.AppliedCouponDiscountMinorUnits,
                    e.AppliedPromotions.Count == 0
                        ? null
                        : [.. e.AppliedPromotions.Select(static p => new OrderGroupAppliedPromotionItem(
                            p.PromotionId,
                            p.StoreId,
                            p.DiscountAmountMinorUnits,
                            p.CurrencyCode))]),
                e.Version),

            OrderGroupRejectedDomainEvent e => OutboxEventDescriptor.Create(
                OrderingEventTypes.OrderGroupRejected,
                new OrderGroupRejectedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.OrderGroupId.Value,
                    e.BuyerId,
                    e.IsExpired,
                    e.Reason),
                e.Version),

            OrderConfirmedDomainEvent e => OutboxEventDescriptor.Create(
                OrderingEventTypes.OrderConfirmed,
                new OrderConfirmedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.SubOrderId.Value,
                    e.OrderGroupId.Value,
                    e.BuyerId,
                    e.StoreId),
                e.Version),

            OrderPackedDomainEvent e => OutboxEventDescriptor.Create(
                OrderingEventTypes.OrderPacked,
                new OrderPackedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.SubOrderId.Value,
                    e.OrderGroupId.Value,
                    e.BuyerId,
                    e.StoreId),
                e.Version),

            OrderShippedDomainEvent e => OutboxEventDescriptor.Create(
                OrderingEventTypes.OrderShipped,
                new OrderShippedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.SubOrderId.Value,
                    e.OrderGroupId.Value,
                    e.BuyerId,
                    e.StoreId,
                    e.ShipmentId),
                e.Version),

            OrderDeliveredDomainEvent e => OutboxEventDescriptor.Create(
                OrderingEventTypes.OrderDelivered,
                new OrderDeliveredIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.SubOrderId.Value,
                    e.OrderGroupId.Value,
                    e.BuyerId,
                    e.StoreId,
                    e.ReturnWindowClosesAt),
                e.Version),

            OrderCancelledDomainEvent e => OutboxEventDescriptor.Create(
                OrderingEventTypes.OrderCancelled,
                new OrderCancelledIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.SubOrderId.Value,
                    e.OrderGroupId.Value,
                    e.BuyerId,
                    e.StoreId,
                    e.RefundableAmount.MinorUnits,
                    e.RefundableAmount.Currency.Code,
                    e.Reason),
                e.Version),

            LineCancelledDomainEvent e => OutboxEventDescriptor.Create(
                OrderingEventTypes.LineCancelled,
                new LineCancelledIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.SubOrderId.Value,
                    e.OrderGroupId.Value,
                    e.OrderLineId.Value,
                    e.StoreId,
                    e.SkuId,
                    e.Quantity,
                    e.LineNetAmount.MinorUnits,
                    e.LineNetAmount.Currency.Code,
                    e.Reason),
                e.Version),

            ReturnWindowClosedDomainEvent e => OutboxEventDescriptor.Create(
                OrderingEventTypes.ReturnWindowClosed,
                new ReturnWindowClosedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.SubOrderId.Value,
                    e.OrderGroupId.Value,
                    e.StoreId,
                    e.Total.MinorUnits,
                    e.Total.Currency.Code),
                e.Version),

            OrderCompletedDomainEvent e => OutboxEventDescriptor.Create(
                OrderingEventTypes.OrderCompleted,
                new OrderCompletedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.SubOrderId.Value,
                    e.OrderGroupId.Value,
                    e.BuyerId,
                    e.StoreId,
                    e.Total.MinorUnits,
                    e.Total.Currency.Code),
                e.Version),

            ReturnRequestedDomainEvent e => OutboxEventDescriptor.Create(
                OrderingEventTypes.ReturnRequested,
                new ReturnRequestedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ReturnRequestId.Value,
                    e.SubOrderId.Value,
                    e.OrderGroupId.Value,
                    e.BuyerId,
                    e.StoreId,
                    e.Reason.ToString(),
                    e.Details,
                    e.PhotoUrls),
                e.Version),

            ReturnApprovedDomainEvent e => OutboxEventDescriptor.Create(
                OrderingEventTypes.ReturnApproved,
                new ReturnApprovedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ReturnRequestId.Value,
                    e.SubOrderId.Value,
                    e.OrderGroupId.Value,
                    e.BuyerId,
                    e.StoreId,
                    e.ApprovedByUserId),
                e.Version),

            ReturnRejectedDomainEvent e => OutboxEventDescriptor.Create(
                OrderingEventTypes.ReturnRejected,
                new ReturnRejectedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ReturnRequestId.Value,
                    e.SubOrderId.Value,
                    e.OrderGroupId.Value,
                    e.BuyerId,
                    e.StoreId,
                    e.RejectedByUserId,
                    e.RejectionReason),
                e.Version),

            ReturnCompletedDomainEvent e => OutboxEventDescriptor.Create(
                OrderingEventTypes.ReturnCompleted,
                new ReturnCompletedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ReturnRequestId.Value,
                    e.SubOrderId.Value,
                    e.OrderGroupId.Value,
                    e.BuyerId,
                    e.StoreId,
                    e.Reason.ToString(),
                    e.RefundAmount.MinorUnits,
                    e.RefundAmount.Currency.Code,
                    e.ResolutionNote),
                e.Version),

            _ => null,
        };
    }
}
