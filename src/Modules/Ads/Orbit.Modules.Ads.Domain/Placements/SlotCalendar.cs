using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Placements;

internal sealed class SlotCalendar
{
    private readonly IReadOnlyList<PlacementBooking> _existingBookings;

    public SlotCalendar(PlacementSlotId slotId, IReadOnlyList<PlacementBooking> existingBookings)
    {
        ArgumentNullException.ThrowIfNull(slotId);
        ArgumentNullException.ThrowIfNull(existingBookings);

        SlotId = slotId;
        _existingBookings = existingBookings;
    }

    public PlacementSlotId SlotId { get; }

    public bool HasConflict(DateRange candidatePeriod)
    {
        ArgumentNullException.ThrowIfNull(candidatePeriod);

        foreach (PlacementBooking booking in _existingBookings)
        {
            if (booking.SlotId == SlotId
                && booking.Status != PlacementBookingStatus.Cancelled
                && booking.Period.Overlaps(candidatePeriod))
            {
                return true;
            }
        }

        return false;
    }

    public Result EnsureAvailable(DateRange candidatePeriod) =>
        HasConflict(candidatePeriod)
            ? BookingErrors.SlotConflict
            : Result.Success();
}
