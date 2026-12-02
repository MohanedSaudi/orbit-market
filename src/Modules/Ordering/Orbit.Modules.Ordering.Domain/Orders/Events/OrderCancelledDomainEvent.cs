using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Checkout;

namespace Orbit.Modules.Ordering.Domain.Orders.Events;

internal sealed record OrderCancelledDomainEvent : DomainEvent
{
    public OrderCancelledDomainEvent(
        SubOrderId subOrderId,
        OrderGroupId orderGroupId,
        Guid buyerId,
        Guid storeId,
        Money refundableAmount,
        string reason,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        SubOrderId = subOrderId;
        OrderGroupId = orderGroupId;
        BuyerId = buyerId;
        StoreId = storeId;
        RefundableAmount = refundableAmount;
        Reason = reason;
    }

    public SubOrderId SubOrderId { get; }

    public OrderGroupId OrderGroupId { get; }

    public Guid BuyerId { get; }

    public Guid StoreId { get; }

    public Money RefundableAmount { get; }

    public string Reason { get; }
}
