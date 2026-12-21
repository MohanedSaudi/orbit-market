namespace Orbit.Modules.Ads.Contracts.Dtos;

public sealed record SponsoredSlotsRequestDto(
    string? Query,
    Guid? CategoryId,
    int MaxSlots,
    DateTimeOffset AsOf);

public sealed record SponsoredSlotDto(
    Guid CampaignId,
    Guid StoreId,
    Guid ProductId,
    int SlotPosition,
    string ClickToken,
    DateTimeOffset TokenExpiresAt);
