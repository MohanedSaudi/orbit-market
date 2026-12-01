namespace Orbit.Modules.Inventory.Domain.StockItems;

internal interface IStockItemRepository
{
    Task<StockItem?> GetByIdAsync(StockItemId id, CancellationToken cancellationToken);

    Task<StockItem?> GetBySkuIdAsync(SkuId skuId, WarehouseId warehouseId, CancellationToken cancellationToken);

    Task<IReadOnlyList<StockItem>> GetBySkuIdsAsync(
        IReadOnlyCollection<SkuId> skuIds,
        CancellationToken cancellationToken);

    void Add(StockItem stockItem);

    void AddRange(IEnumerable<StockItem> stockItems);
}
