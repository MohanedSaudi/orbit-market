namespace Orbit.Modules.Ordering.Contracts.IntegrationEvents;

public sealed record OrderConfirmedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid SubOrderId,
    Guid OrderGroupId,
    Guid BuyerId,
    Guid StoreId);
