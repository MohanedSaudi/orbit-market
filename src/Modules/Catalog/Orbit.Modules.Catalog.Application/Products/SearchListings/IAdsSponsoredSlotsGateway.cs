namespace Orbit.Modules.Catalog.Application.Products.SearchListings;

internal sealed record SponsoredSlotItem(
    Guid CampaignId,
    Guid StoreId,
    Guid ProductId,
    int SlotPosition,
    string ClickToken,
    DateTimeOffset TokenExpiresAt,
    bool IsSponsored = true);

internal sealed record SponsoredBannerItem(
    Guid BookingId,
    Guid SlotId,
    Guid StoreId,
    string? CreativeUrl,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    bool IsSponsored = true);

internal sealed record SponsoredPlacementResult(
    IReadOnlyList<SponsoredSlotItem> Slots,
    IReadOnlyList<SponsoredBannerItem> Banners,
    bool Degraded);

internal interface IAdsSponsoredSlotsGateway
{
    Task<SponsoredPlacementResult> GetSponsoredContentAsync(
        string? query,
        Guid? categoryId,
        string? bannerSlotCode,
        int maxSlots,
        CancellationToken cancellationToken);
}
