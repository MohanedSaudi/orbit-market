using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Inventory.Domain.Reservations.Events;

internal sealed record ReservationCommittedDomainEvent : DomainEvent
{
    public ReservationCommittedDomainEvent(
        ReservationId reservationId,
        Guid orderGroupId,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        ReservationId = reservationId;
        OrderGroupId = orderGroupId;
    }

    public ReservationId ReservationId { get; }

    public Guid OrderGroupId { get; }
}
