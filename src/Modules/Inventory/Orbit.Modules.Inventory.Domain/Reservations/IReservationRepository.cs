namespace Orbit.Modules.Inventory.Domain.Reservations;

internal interface IReservationRepository
{
    Task<Reservation?> GetByIdAsync(ReservationId id, CancellationToken cancellationToken);

    Task<Reservation?> GetByOrderGroupIdAsync(Guid orderGroupId, CancellationToken cancellationToken);

    void Add(Reservation reservation);
}
