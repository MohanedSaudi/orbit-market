using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Ads.Contracts.Dtos;

namespace Orbit.Modules.Ads.Application.Placements.GetActivePlacements;

internal sealed record GetActivePlacementsQuery(string SlotCode)
    : IQuery<IReadOnlyList<PlacementBookingDto>>;
