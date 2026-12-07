using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Pricing.Domain.Promotions;
using Orbit.Modules.Pricing.Infrastructure.Persistence;

namespace Orbit.Modules.Pricing.Infrastructure.Promotions;

internal sealed class PromotionRepository(PricingDbContext dbContext) : IPromotionRepository
{
    public Task<Promotion?> GetByIdAsync(PromotionId promotionId, CancellationToken cancellationToken) =>
        dbContext.Promotions.FirstOrDefaultAsync(p => p.Id == promotionId, cancellationToken);

    public void Add(Promotion promotion)
    {
        ArgumentNullException.ThrowIfNull(promotion);
        dbContext.Promotions.Add(promotion);
    }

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
