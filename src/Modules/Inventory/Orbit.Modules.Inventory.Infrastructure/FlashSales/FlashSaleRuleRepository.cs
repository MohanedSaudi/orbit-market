using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Inventory.Domain.FlashSales;
using Orbit.Modules.Inventory.Domain.StockItems;
using Orbit.Modules.Inventory.Infrastructure.Persistence;

namespace Orbit.Modules.Inventory.Infrastructure.FlashSales;

internal sealed class FlashSaleRuleRepository(InventoryDbContext dbContext) : IFlashSaleRuleRepository
{
    public Task<FlashSaleRule?> GetByIdAsync(FlashSaleRuleId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        return dbContext.FlashSaleRules
            .Include("_buckets")
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
    }

    public Task<FlashSaleRule?> GetActiveForSkuAsync(
        SkuId skuId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(skuId);
        DateTimeOffset now = utcNow.ToUniversalTime();
        return dbContext.FlashSaleRules
            .Include("_buckets")
            .Where(r => r.SkuId == skuId && r.IsActive && r.StartsAt <= now && r.EndsAt > now)
            .OrderByDescending(r => r.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<bool> HasOverlappingActiveRuleAsync(
        SkuId skuId,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(skuId);
        DateTimeOffset utcStartsAt = startsAt.ToUniversalTime();
        DateTimeOffset utcEndsAt = endsAt.ToUniversalTime();

        return dbContext.FlashSaleRules
            .AsNoTracking()
            .AnyAsync(
                r => r.SkuId == skuId
                     && r.IsActive
                     && r.StartsAt < utcEndsAt
                     && r.EndsAt > utcStartsAt,
                cancellationToken);
    }

    public void Add(FlashSaleRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        dbContext.FlashSaleRules.Add(rule);
    }
}
