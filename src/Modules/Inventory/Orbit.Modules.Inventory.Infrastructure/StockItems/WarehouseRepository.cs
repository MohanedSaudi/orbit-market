using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Inventory.Domain.StockItems;
using Orbit.Modules.Inventory.Infrastructure.Persistence;

namespace Orbit.Modules.Inventory.Infrastructure.StockItems;

internal sealed class WarehouseRepository(InventoryDbContext dbContext) : IWarehouseRepository
{
    public Task<Warehouse?> GetDefaultByStoreIdAsync(Guid storeId, CancellationToken cancellationToken) =>
        dbContext.Warehouses
            .OrderByDescending(x => x.IsDefault)
            .ThenBy(x => x.CreatedAt)
            .FirstOrDefaultAsync(x => x.StoreId == storeId && x.IsActive, cancellationToken);

    public async Task<IReadOnlyList<Warehouse>> GetByStoreIdAsync(Guid storeId, CancellationToken cancellationToken) =>
        await dbContext.Warehouses
            .Where(x => x.StoreId == storeId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public void Add(Warehouse warehouse) => dbContext.Warehouses.Add(warehouse);
}
