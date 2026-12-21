using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Application.Products.SearchListings;

internal sealed record SearchListingsResponse(
    IReadOnlyList<ListingSummaryDto> Items,
    string? NextCursor,
    bool HasMore,
    string AppliedSort,
    IReadOnlyList<SponsoredSlotItem>? SponsoredSlots = null,
    IReadOnlyList<SponsoredBannerItem>? SponsoredBanners = null);
