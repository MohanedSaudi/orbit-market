using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Infrastructure.Persistence;

namespace Orbit.Modules.Ads.Infrastructure.Campaigns;

internal sealed class CampaignRepository(AdsDbContext dbContext) : ICampaignRepository
{
    public Task<Campaign?> GetByIdAsync(CampaignId id, CancellationToken cancellationToken) =>
        dbContext.Campaigns.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Campaign>> GetActiveByStoreIdAsync(
        Guid storeId,
        CancellationToken cancellationToken) =>
        await dbContext.Campaigns
            .Where(c => c.StoreId == storeId
                && (c.Status == CampaignStatus.Active || c.Status == CampaignStatus.BudgetExhausted))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<IReadOnlyList<Campaign>> GetActiveTargetingProductAsync(
        Guid storeId,
        Guid productId,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Campaign> live = await GetActiveByStoreIdAsync(storeId, cancellationToken)
            .ConfigureAwait(false);
        return [.. live.Where(c => c.Targeting.ProductIds.Contains(productId))];
    }

    public async Task AddAsync(Campaign campaign, CancellationToken cancellationToken) =>
        await dbContext.Campaigns.AddAsync(campaign, cancellationToken).ConfigureAwait(false);
}
