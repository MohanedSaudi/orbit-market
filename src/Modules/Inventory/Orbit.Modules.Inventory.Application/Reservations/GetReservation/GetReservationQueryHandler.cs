using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Inventory.Domain.Reservations;

namespace Orbit.Modules.Inventory.Application.Reservations.GetReservation;

internal sealed class GetReservationQueryHandler(
    IReservationReadRepository readRepository) : IQueryHandler<GetReservationQuery, ReservationDto>
{
    public async Task<Result<ReservationDto>> HandleAsync(
        GetReservationQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        ReservationDto? dto = await readRepository
            .GetByIdAsync(request.ReservationId, cancellationToken)
            .ConfigureAwait(false);

        return dto is null
            ? Result.Failure<ReservationDto>(ReservationErrors.ReservationNotFound)
            : Result.Success(dto);
    }
}
