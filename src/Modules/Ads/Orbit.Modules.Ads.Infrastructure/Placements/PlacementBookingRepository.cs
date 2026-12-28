using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Ads.Domain.Placements;
using Orbit.Modules.Ads.Infrastructure.Persistence;

namespace Orbit.Modules.Ads.Infrastructure.Placements;

internal sealed class PlacementBookingRepository(AdsDbContext dbContext) : IPlacementBookingRepository
{
    public Task<PlacementSlot?> GetSlotByIdAsync(PlacementSlotId slotId, CancellationToken cancellationToken) =>
        dbContext.PlacementSlots.FirstOrDefaultAsync(s => s.Id == slotId, cancellationToken);

    public async Task<PlacementSlot?> GetSlotByIdForUpdateAsync(
        PlacementSlotId slotId,
        CancellationToken cancellationToken)
    {
        await dbContext.Database
            .ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM ads.placement_slots WHERE id = {slotId.Value} FOR UPDATE",
                cancellationToken)
            .ConfigureAwait(false);

        return await dbContext.PlacementSlots
            .FirstOrDefaultAsync(s => s.Id == slotId, cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<PlacementSlot?> GetSlotByCodeAsync(string code, CancellationToken cancellationToken)
    {
        string normalized = (code ?? string.Empty).Trim().ToLowerInvariant();
        return dbContext.PlacementSlots.FirstOrDefaultAsync(s => s.Code == normalized, cancellationToken);
    }

    public Task<PlacementBooking?> GetBookingByIdAsync(PlacementBookingId bookingId, CancellationToken cancellationToken) =>
        dbContext.PlacementBookings.FirstOrDefaultAsync(b => b.Id == bookingId, cancellationToken);

    public async Task<IReadOnlyList<PlacementBooking>> GetActiveBookingsForSlotAsync(
        PlacementSlotId slotId,
        CancellationToken cancellationToken) =>
        await dbContext.PlacementBookings
            .Where(b => b.SlotId == slotId && b.Status != PlacementBookingStatus.Cancelled)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task AddSlotAsync(PlacementSlot slot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(slot);
        await dbContext.PlacementSlots.AddAsync(slot, cancellationToken).ConfigureAwait(false);
    }

    public async Task AddBookingAsync(PlacementBooking booking, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(booking);
        await dbContext.PlacementBookings.AddAsync(booking, cancellationToken).ConfigureAwait(false);
    }
}
