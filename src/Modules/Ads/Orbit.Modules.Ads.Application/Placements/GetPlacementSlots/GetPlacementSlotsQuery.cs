using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Ads.Contracts.Dtos;

namespace Orbit.Modules.Ads.Application.Placements.GetPlacementSlots;

internal sealed record GetPlacementSlotsQuery(bool ActiveOnly = true)
    : IQuery<IReadOnlyList<PlacementSlotDto>>;
