using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Contracts.Dtos;

namespace Orbit.Modules.Ads.Application.Placements.GetPlacementSlots;

internal sealed class GetPlacementSlotsQueryHandler(IAdsReadStore readStore)
    : IQueryHandler<GetPlacementSlotsQuery, IReadOnlyList<PlacementSlotDto>>
{
    public async Task<Result<IReadOnlyList<PlacementSlotDto>>> HandleAsync(
        GetPlacementSlotsQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        IReadOnlyList<PlacementSlotDto> slots = await readStore
            .GetPlacementSlotsAsync(request.ActiveOnly, cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(slots);
    }
}
