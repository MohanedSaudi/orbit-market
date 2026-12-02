namespace Orbit.Modules.Ordering.Contracts.IntegrationEvents;

public sealed record OrderCompletedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid SubOrderId,
    Guid OrderGroupId,
    Guid BuyerId,
    Guid StoreId,
    long TotalMinorUnits,
    string CurrencyCode);
