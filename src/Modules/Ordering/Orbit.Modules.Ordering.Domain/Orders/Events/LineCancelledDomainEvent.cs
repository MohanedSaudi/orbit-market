using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Checkout;

namespace Orbit.Modules.Ordering.Domain.Orders.Events;

internal sealed record LineCancelledDomainEvent : DomainEvent
{
    public LineCancelledDomainEvent(
        SubOrderId subOrderId,
        OrderGroupId orderGroupId,
        OrderLineId orderLineId,
        Guid storeId,
        Guid skuId,
        int quantity,
        Money lineNetAmount,
        string reason,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        SubOrderId = subOrderId;
        OrderGroupId = orderGroupId;
        OrderLineId = orderLineId;
        StoreId = storeId;
        SkuId = skuId;
        Quantity = quantity;
        LineNetAmount = lineNetAmount;
        Reason = reason;
    }

    public SubOrderId SubOrderId { get; }

    public OrderGroupId OrderGroupId { get; }

    public OrderLineId OrderLineId { get; }

    public Guid StoreId { get; }

    public Guid SkuId { get; }

    public int Quantity { get; }

    public Money LineNetAmount { get; }

    public string Reason { get; }
}
