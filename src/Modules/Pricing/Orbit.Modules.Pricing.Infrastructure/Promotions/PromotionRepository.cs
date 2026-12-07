using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Pricing.Domain.Promotions;
using Orbit.Modules.Pricing.Infrastructure.Persistence;

namespace Orbit.Modules.Pricing.Infrastructure.Promotions;

internal sealed class PromotionRepository(PricingDbContext dbContext) : IPromotionRepository
{
    public Task<Promotion?> GetByIdAsync(PromotionId promotionId, CancellationToken cancellationToken) =>
        dbContext.Promotions.FirstOrDefaultAsync(p => p.Id == promotionId, cancellationToken);

    public async Task<IReadOnlyList<Promotion>> GetActiveByStoreIdsAsync(
        IReadOnlyCollection<Guid> storeIds,
        DateTimeOffset asOfUtc,
        CancellationToken cancellationToken)
    {
        if (storeIds.Count == 0)
        {
            return [];
        }

        DateTimeOffset utc = asOfUtc.ToUniversalTime();
        return await dbContext.Promotions
            .Where(p =>
                storeIds.Contains(p.StoreId)
                && p.IsActive
                && p.ExpiredAt == null
                && p.EffectiveWindow.Start <= utc
                && p.EffectiveWindow.End > utc)
            .OrderByDescending(p => p.Priority)
            .ThenBy(p => p.EffectiveWindow.Start)
            .ThenBy(p => p.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public void Add(Promotion promotion)
    {
        ArgumentNullException.ThrowIfNull(promotion);
        dbContext.Promotions.Add(promotion);
    }

    public async Task<IReadOnlyList<Promotion>> GetExpiredActiveAsync(
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken)
    {
        DateTimeOffset utc = asOfUtc.ToUniversalTime();
        if (dbContext.Database.IsRelational())
        {
            List<Guid> lockedIds = await dbContext.Database
                .SqlQuery<Guid>(
                    $"""
                    SELECT id AS "Value"
                    FROM pricing.promotions
                    WHERE is_active = TRUE
                      AND expired_at IS NULL
                      AND ends_at <= {utc}
                    ORDER BY ends_at ASC, id ASC
                    LIMIT {batchSize}
                    FOR UPDATE SKIP LOCKED
                    """)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (lockedIds.Count == 0)
            {
                return [];
            }

            List<PromotionId> typedIds = [.. lockedIds.Select(PromotionId.From)];
            return await dbContext.Promotions
                .Where(p => typedIds.Contains(p.Id))
                .OrderBy(p => p.EffectiveWindow.End)
                .ThenBy(p => p.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        return await dbContext.Promotions
            .Where(p => p.IsActive && p.ExpiredAt == null && p.EffectiveWindow.End <= utc)
            .OrderBy(p => p.EffectiveWindow.End)
            .ThenBy(p => p.Id)
            .Take(batchSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<PlatformCampaign?> GetPlatformCampaignByIdAsync(
        PlatformCampaignId campaignId,
        CancellationToken cancellationToken) =>
        dbContext.PlatformCampaigns.FirstOrDefaultAsync(c => c.Id == campaignId, cancellationToken);

    public void AddPlatformCampaign(PlatformCampaign campaign)
    {
        ArgumentNullException.ThrowIfNull(campaign);
        dbContext.PlatformCampaigns.Add(campaign);
    }

    public Task<bool> HasStoreOptInForCampaignAsync(
        PlatformCampaignId campaignId,
        Guid storeId,
        CancellationToken cancellationToken) =>
        dbContext.Promotions.AnyAsync(
            p => p.CampaignId == campaignId && p.StoreId == storeId,
            cancellationToken);

    public async Task<IReadOnlyList<PromotionBudgetUsage>> GetActiveBudgetUsagesByOrderGroupAsync(
        Guid orderGroupId,
        Guid? storeId,
        CancellationToken cancellationToken)
    {
        IQueryable<PromotionBudgetUsage> query = dbContext.PromotionBudgetUsages
            .Where(u => u.OrderGroupId == orderGroupId && u.Status == PromotionBudgetUsageStatus.Reserved);

        if (storeId.HasValue)
        {
            Guid targetStoreId = storeId.Value;
            query = query.Where(u => u.StoreId == targetStoreId);
        }

        return await query.ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<bool> HasBudgetUsageForOrderGroupAsync(
        Guid orderGroupId,
        IReadOnlyCollection<PromotionId> promotionIds,
        CancellationToken cancellationToken)
    {
        if (promotionIds.Count == 0)
        {
            return Task.FromResult(false);
        }

        return dbContext.PromotionBudgetUsages.AnyAsync(
            u => u.OrderGroupId == orderGroupId && promotionIds.Contains(u.PromotionId),
            cancellationToken);
    }

    public void AddBudgetUsage(PromotionBudgetUsage usage)
    {
        ArgumentNullException.ThrowIfNull(usage);
        dbContext.PromotionBudgetUsages.Add(usage);
    }
}
