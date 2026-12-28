namespace Orbit.Modules.Ads.Domain.Placements;

internal interface IPlacementBookingRepository
{
    Task<PlacementSlot?> GetSlotByIdAsync(PlacementSlotId slotId, CancellationToken cancellationToken);

    Task<PlacementSlot?> GetSlotByIdForUpdateAsync(PlacementSlotId slotId, CancellationToken cancellationToken);

    Task<PlacementSlot?> GetSlotByCodeAsync(string code, CancellationToken cancellationToken);

    Task<PlacementBooking?> GetBookingByIdAsync(PlacementBookingId bookingId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacementBooking>> GetActiveBookingsForSlotAsync(
        PlacementSlotId slotId,
        CancellationToken cancellationToken);

    Task AddSlotAsync(PlacementSlot slot, CancellationToken cancellationToken);

    Task AddBookingAsync(PlacementBooking booking, CancellationToken cancellationToken);
}
