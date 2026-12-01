using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Domain.Reservations.Events;

internal sealed record ReservedLineSnapshot(StockItemId StockItemId, SkuId SkuId, int Quantity);

internal sealed record StockReservedDomainEvent : DomainEvent
{
    public StockReservedDomainEvent(
        ReservationId reservationId,
        Guid orderGroupId,
        DateTimeOffset expiresAt,
        IReadOnlyList<ReservedLineSnapshot> lines,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        ReservationId = reservationId;
        OrderGroupId = orderGroupId;
        ExpiresAt = expiresAt;
        Lines = lines;
    }

    public ReservationId ReservationId { get; }

    public Guid OrderGroupId { get; }

    public DateTimeOffset ExpiresAt { get; }

    public IReadOnlyList<ReservedLineSnapshot> Lines { get; }
}
