namespace Orbit.Modules.Inventory.Contracts.IntegrationEvents;

public sealed record StockAdjustedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid StockItemId,
    Guid StoreId,
    Guid SkuId,
    int Delta,
    int OnHandAfter,
    int AvailableAfter,
    string Reason);
