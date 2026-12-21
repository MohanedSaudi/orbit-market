namespace Orbit.Modules.Ads.Domain.Campaigns;

internal interface ICampaignRepository
{
    Task<Campaign?> GetByIdAsync(CampaignId id, CancellationToken cancellationToken);

    Task<IReadOnlyList<Campaign>> GetActiveByStoreIdAsync(Guid storeId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Campaign>> GetActiveTargetingProductAsync(
        Guid storeId,
        Guid productId,
        CancellationToken cancellationToken);

    Task AddAsync(Campaign campaign, CancellationToken cancellationToken);
}
