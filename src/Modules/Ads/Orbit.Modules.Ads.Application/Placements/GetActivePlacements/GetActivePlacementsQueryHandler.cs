using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Contracts.Dtos;

namespace Orbit.Modules.Ads.Application.Placements.GetActivePlacements;

internal sealed class GetActivePlacementsQueryHandler(
    IAdsReadStore readStore,
    TimeProvider timeProvider)
    : IQueryHandler<GetActivePlacementsQuery, IReadOnlyList<PlacementBookingDto>>
{
    public async Task<Result<IReadOnlyList<PlacementBookingDto>>> HandleAsync(
        GetActivePlacementsQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        IReadOnlyList<PlacementBookingDto> placements = await readStore
            .GetActivePlacementsAsync(request.SlotCode.Trim(), timeProvider.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(placements);
    }
}
