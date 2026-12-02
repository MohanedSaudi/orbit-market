using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Checkout;

namespace Orbit.Modules.Ordering.Domain.Orders.Events;

internal sealed record OrderConfirmedDomainEvent : DomainEvent
{
    public OrderConfirmedDomainEvent(
        SubOrderId subOrderId,
        OrderGroupId orderGroupId,
        Guid buyerId,
        Guid storeId,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        SubOrderId = subOrderId;
        OrderGroupId = orderGroupId;
        BuyerId = buyerId;
        StoreId = storeId;
    }

    public SubOrderId SubOrderId { get; }

    public OrderGroupId OrderGroupId { get; }

    public Guid BuyerId { get; }

    public Guid StoreId { get; }
}
