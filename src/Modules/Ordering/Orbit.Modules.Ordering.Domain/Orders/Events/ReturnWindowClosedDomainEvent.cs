using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Checkout;

namespace Orbit.Modules.Ordering.Domain.Orders.Events;

internal sealed record ReturnWindowClosedDomainEvent : DomainEvent
{
    public ReturnWindowClosedDomainEvent(
        SubOrderId subOrderId,
        OrderGroupId orderGroupId,
        Guid storeId,
        Money total,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        SubOrderId = subOrderId;
        OrderGroupId = orderGroupId;
        StoreId = storeId;
        Total = total;
    }

    public SubOrderId SubOrderId { get; }

    public OrderGroupId OrderGroupId { get; }

    public Guid StoreId { get; }

    public Money Total { get; }
}
