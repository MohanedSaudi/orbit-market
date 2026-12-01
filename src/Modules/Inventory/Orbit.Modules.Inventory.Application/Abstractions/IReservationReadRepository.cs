using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Application.Abstractions;

internal interface IReservationReadRepository
{
    Task<ReservationDto?> GetByIdAsync(Guid reservationId, CancellationToken cancellationToken);
}
