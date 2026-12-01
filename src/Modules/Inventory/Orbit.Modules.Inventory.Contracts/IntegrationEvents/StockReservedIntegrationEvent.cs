namespace Orbit.Modules.Inventory.Contracts.IntegrationEvents;

public sealed record ReservedSkuQuantity(
    Guid StockItemId,
    Guid SkuId,
    int Quantity);

public sealed record StockReservedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ReservationId,
    Guid OrderGroupId,
    DateTimeOffset ExpiresAt,
    IReadOnlyList<ReservedSkuQuantity> Lines);
