using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Inventory.Domain.StockItems;
using Orbit.Modules.Inventory.Infrastructure.Persistence;

namespace Orbit.Modules.Inventory.Infrastructure.StockItems;

internal sealed class StockItemRepository(InventoryDbContext dbContext) : IStockItemRepository
{
    public Task<StockItem?> GetByIdAsync(StockItemId id, CancellationToken cancellationToken) =>
        dbContext.StockItems.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<StockItem?> GetBySkuIdAsync(SkuId skuId, WarehouseId warehouseId, CancellationToken cancellationToken) =>
        dbContext.StockItems.FirstOrDefaultAsync(
            x => x.SkuId == skuId && x.WarehouseId == warehouseId,
            cancellationToken);

    public async Task<IReadOnlyList<StockItem>> GetBySkuIdsAsync(
        IReadOnlyCollection<SkuId> skuIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(skuIds);

        if (skuIds.Count == 0)
        {
            return [];
        }

        return await dbContext.StockItems
            .Where(x => skuIds.Contains(x.SkuId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public void Add(StockItem stockItem) => dbContext.StockItems.Add(stockItem);

    public void AddRange(IEnumerable<StockItem> stockItems) => dbContext.StockItems.AddRange(stockItems);
}
