using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Domain.Reservations.Events;

internal sealed record StockReservationFailedDomainEvent : DomainEvent
{
    public StockReservationFailedDomainEvent(
        Guid orderGroupId,
        SkuId failedSkuId,
        int requestedQuantity,
        int availableQuantity,
        string reasonCode,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        OrderGroupId = orderGroupId;
        FailedSkuId = failedSkuId;
        RequestedQuantity = requestedQuantity;
        AvailableQuantity = availableQuantity;
        ReasonCode = reasonCode;
    }

    public Guid OrderGroupId { get; }

    public SkuId FailedSkuId { get; }

    public int RequestedQuantity { get; }

    public int AvailableQuantity { get; }

    public string ReasonCode { get; }
}
