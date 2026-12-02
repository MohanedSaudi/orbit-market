using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Checkout;

namespace Orbit.Modules.Ordering.Domain.Orders.Events;

internal sealed record OrderCompletedDomainEvent : DomainEvent
{
    public OrderCompletedDomainEvent(
        SubOrderId subOrderId,
        OrderGroupId orderGroupId,
        Guid buyerId,
        Guid storeId,
        Money total,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        SubOrderId = subOrderId;
        OrderGroupId = orderGroupId;
        BuyerId = buyerId;
        StoreId = storeId;
        Total = total;
    }

    public SubOrderId SubOrderId { get; }

    public OrderGroupId OrderGroupId { get; }

    public Guid BuyerId { get; }

    public Guid StoreId { get; }

    public Money Total { get; }
}
