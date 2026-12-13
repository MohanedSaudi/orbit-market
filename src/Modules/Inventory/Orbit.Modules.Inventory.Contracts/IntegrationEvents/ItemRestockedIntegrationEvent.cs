namespace Orbit.Modules.Inventory.Contracts.IntegrationEvents;

public sealed record ItemRestockedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid InspectionResultId,
    Guid SubOrderId,
    Guid ShipmentId,
    Guid StoreId,
    Guid StockItemId,
    Guid SkuId,
    int Quantity,
    int OnHandAfter,
    int AvailableAfter);
