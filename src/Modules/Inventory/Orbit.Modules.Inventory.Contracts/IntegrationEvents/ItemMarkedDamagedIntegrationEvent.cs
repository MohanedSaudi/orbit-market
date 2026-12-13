namespace Orbit.Modules.Inventory.Contracts.IntegrationEvents;

public sealed record ItemMarkedDamagedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid InspectionResultId,
    Guid DamagedStockEntryId,
    Guid SubOrderId,
    Guid ShipmentId,
    Guid StoreId,
    Guid StockItemId,
    Guid SkuId,
    int Quantity,
    string? Notes);
