using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Domain.FlashSales;

internal interface IFlashSaleRuleRepository
{
    Task<FlashSaleRule?> GetByIdAsync(FlashSaleRuleId id, CancellationToken cancellationToken);

    Task<FlashSaleRule?> GetActiveForSkuAsync(
        SkuId skuId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken);

    Task<bool> HasOverlappingActiveRuleAsync(
        SkuId skuId,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        CancellationToken cancellationToken);

    void Add(FlashSaleRule rule);
}
