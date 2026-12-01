namespace Orbit.Modules.Inventory.Contracts.IntegrationEvents;

public sealed record StockLowIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid StockItemId,
    Guid StoreId,
    Guid SkuId,
    int Available,
    int Threshold);
