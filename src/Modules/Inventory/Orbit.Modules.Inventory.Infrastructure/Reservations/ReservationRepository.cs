using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Inventory.Domain.Reservations;
using Orbit.Modules.Inventory.Infrastructure.Persistence;

namespace Orbit.Modules.Inventory.Infrastructure.Reservations;

internal sealed class ReservationRepository(InventoryDbContext dbContext) : IReservationRepository
{
    public Task<Reservation?> GetByIdAsync(ReservationId id, CancellationToken cancellationToken) =>
        dbContext.Reservations
            .Include("_lines")
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<Reservation?> GetByOrderGroupIdAsync(Guid orderGroupId, CancellationToken cancellationToken) =>
        dbContext.Reservations
            .Include("_lines")
            .FirstOrDefaultAsync(x => x.OrderGroupId == orderGroupId, cancellationToken);

    public void Add(Reservation reservation) => dbContext.Reservations.Add(reservation);
}
