namespace Orbit.Modules.Inventory.Contracts.IntegrationEvents;

public sealed record StockReservationFailedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid OrderGroupId,
    Guid FailedSkuId,
    int RequestedQuantity,
    int AvailableQuantity,
    string ReasonCode);
