using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Checkout;

namespace Orbit.Modules.Ordering.Domain.Orders.Events;

internal sealed record OrderShippedDomainEvent : DomainEvent
{
    public OrderShippedDomainEvent(
        SubOrderId subOrderId,
        OrderGroupId orderGroupId,
        Guid buyerId,
        Guid storeId,
        Guid shipmentId,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        SubOrderId = subOrderId;
        OrderGroupId = orderGroupId;
        BuyerId = buyerId;
        StoreId = storeId;
        ShipmentId = shipmentId;
    }

    public SubOrderId SubOrderId { get; }

    public OrderGroupId OrderGroupId { get; }

    public Guid BuyerId { get; }

    public Guid StoreId { get; }

    public Guid ShipmentId { get; }
}
