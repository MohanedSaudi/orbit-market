using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Ads.Contracts.Dtos;

namespace Orbit.Modules.Ads.Application.Placements.GetPlacementCalendar;

internal sealed record GetPlacementCalendarQuery(
    Guid StoreId,
    Guid SlotId,
    DateTimeOffset From,
    DateTimeOffset To) : IQuery<PlacementCalendarDto>;
