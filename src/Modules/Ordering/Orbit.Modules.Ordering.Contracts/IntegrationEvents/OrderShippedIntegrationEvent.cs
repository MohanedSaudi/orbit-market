namespace Orbit.Modules.Ordering.Contracts.IntegrationEvents;

public sealed record OrderShippedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid SubOrderId,
    Guid OrderGroupId,
    Guid BuyerId,
    Guid StoreId,
    Guid ShipmentId);
