using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Inventory.Domain.Reservations.Events;

internal sealed record ReservationReleasedDomainEvent : DomainEvent
{
    public ReservationReleasedDomainEvent(
        ReservationId reservationId,
        Guid orderGroupId,
        string reason,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        ReservationId = reservationId;
        OrderGroupId = orderGroupId;
        Reason = reason;
    }

    public ReservationId ReservationId { get; }

    public Guid OrderGroupId { get; }

    public string Reason { get; }
}
