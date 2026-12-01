using Orbit.Modules.Inventory.Domain.Reservations;

namespace Orbit.Modules.Inventory.Application.Reservations.ExpireReservations;

internal interface IExpiredReservationBatchClaimer
{
    Task<IReadOnlyList<Reservation>> ClaimExpiredBatchAsync(
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken);
}
