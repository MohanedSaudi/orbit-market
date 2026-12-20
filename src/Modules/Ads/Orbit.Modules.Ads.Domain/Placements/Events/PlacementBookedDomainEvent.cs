using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Placements.Events;

internal sealed record PlacementBookedDomainEvent : DomainEvent
{
    public PlacementBookedDomainEvent(
        PlacementBookingId bookingId,
        PlacementSlotId slotId,
        Guid storeId,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        Money totalFee,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        BookingId = bookingId;
        SlotId = slotId;
        StoreId = storeId;
        StartsAt = startsAt;
        EndsAt = endsAt;
        TotalFee = totalFee;
    }

    public PlacementBookingId BookingId { get; }

    public PlacementSlotId SlotId { get; }

    public Guid StoreId { get; }

    public DateTimeOffset StartsAt { get; }

    public DateTimeOffset EndsAt { get; }

    public Money TotalFee { get; }
}
