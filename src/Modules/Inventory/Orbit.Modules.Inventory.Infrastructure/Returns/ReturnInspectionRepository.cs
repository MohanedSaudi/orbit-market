using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Inventory.Domain.Returns;
using Orbit.Modules.Inventory.Infrastructure.Persistence;

namespace Orbit.Modules.Inventory.Infrastructure.Returns;

internal sealed class ReturnInspectionRepository(InventoryDbContext dbContext) : IReturnInspectionRepository
{
    public Task<InspectionResult?> GetBySubOrderIdAsync(Guid subOrderId, CancellationToken cancellationToken) =>
        dbContext.ReturnInspections.FirstOrDefaultAsync(x => x.SubOrderId == subOrderId, cancellationToken);

    public Task<bool> ExistsForShipmentAsync(Guid shipmentId, CancellationToken cancellationToken) =>
        dbContext.ReturnInspections.AnyAsync(x => x.ShipmentId == shipmentId, cancellationToken);

    public void Add(InspectionResult inspection) => dbContext.ReturnInspections.Add(inspection);

    public void AddDamagedStock(DamagedStockEntry entry) => dbContext.DamagedStock.Add(entry);
}
