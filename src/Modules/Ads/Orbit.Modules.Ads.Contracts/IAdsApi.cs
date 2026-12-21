using Orbit.Modules.Ads.Contracts.Dtos;

namespace Orbit.Modules.Ads.Contracts;

public interface IAdsApi
{
    Task<AdWalletDto?> GetAdWalletAsync(Guid storeId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacementBookingDto>> GetActivePlacementsAsync(
        string slotCode,
        DateTimeOffset asOf,
        CancellationToken cancellationToken);

    Task<CampaignDto?> GetCampaignAsync(Guid campaignId, CancellationToken cancellationToken);

    Task<IReadOnlyList<SponsoredSlotDto>> GetSponsoredSlotsAsync(
        SponsoredSlotsRequestDto request,
        CancellationToken cancellationToken);
}
