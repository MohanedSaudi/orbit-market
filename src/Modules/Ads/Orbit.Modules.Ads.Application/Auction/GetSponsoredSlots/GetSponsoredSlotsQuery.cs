using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Ads.Contracts.Dtos;

namespace Orbit.Modules.Ads.Application.Auction.GetSponsoredSlots;

internal sealed record GetSponsoredSlotsQuery(
    string? Query,
    Guid? CategoryId,
    int MaxSlots = 3) : IQuery<IReadOnlyList<SponsoredSlotDto>>;
