namespace Orbit.Modules.Ordering.Contracts.IntegrationEvents;

public sealed record OrderPackedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid SubOrderId,
    Guid OrderGroupId,
    Guid BuyerId,
    Guid StoreId);
