namespace Orbit.Modules.Inventory.Domain.Returns;

internal interface IReturnInspectionRepository
{
    Task<InspectionResult?> GetBySubOrderIdAsync(Guid subOrderId, CancellationToken cancellationToken);

    Task<bool> ExistsForShipmentAsync(Guid shipmentId, CancellationToken cancellationToken);

    void Add(InspectionResult inspection);

    void AddDamagedStock(DamagedStockEntry entry);
}
