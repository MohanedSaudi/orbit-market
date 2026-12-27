using Orbit.Modules.Ads.Contracts.Dtos;

namespace Orbit.Modules.Ads.Application.Abstractions;

internal sealed record AuctionCandidateRecord(
    Guid CampaignId,
    Guid StoreId,
    long MaxCpcMinorUnits,
    string CurrencyCode,
    IReadOnlyList<Guid> ProductIds,
    decimal? QualityScore = null);

internal interface IAdsReadStore
{
    Task<IReadOnlyList<AuctionCandidateRecord>> GetActiveAuctionCandidatesAsync(
        string? query,
        Guid? categoryId,
        DateTimeOffset asOf,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacementBookingDto>> GetActivePlacementsAsync(
        string slotCode,
        DateTimeOffset asOf,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacementSlotDto>> GetPlacementSlotsAsync(
        bool activeOnly,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacementBookingDto>> GetPlacementCalendarAsync(
        Guid slotId,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken);

    Task<AdWalletDto?> GetWalletByStoreIdAsync(
        Guid storeId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<WalletEntryDto>> GetRecentWalletEntriesAsync(
        Guid walletId,
        int limit,
        CancellationToken cancellationToken);

    Task<CampaignDto?> GetCampaignByIdAsync(
        Guid campaignId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<CampaignPerformanceDto>> GetStoreCampaignsAsync(
        Guid storeId,
        CancellationToken cancellationToken);
}
