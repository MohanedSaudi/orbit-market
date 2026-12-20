using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Placements.Events;

internal sealed record PlacementCancelledDomainEvent : DomainEvent
{
    public PlacementCancelledDomainEvent(
        PlacementBookingId bookingId,
        PlacementSlotId slotId,
        Guid storeId,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        BookingId = bookingId;
        SlotId = slotId;
        StoreId = storeId;
    }

    public PlacementBookingId BookingId { get; }

    public PlacementSlotId SlotId { get; }

    public Guid StoreId { get; }
}
