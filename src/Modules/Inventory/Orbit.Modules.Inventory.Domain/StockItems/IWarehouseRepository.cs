namespace Orbit.Modules.Inventory.Domain.StockItems;

internal interface IWarehouseRepository
{
    Task<Warehouse?> GetDefaultByStoreIdAsync(Guid storeId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Warehouse>> GetByStoreIdAsync(Guid storeId, CancellationToken cancellationToken);

    void Add(Warehouse warehouse);
}
