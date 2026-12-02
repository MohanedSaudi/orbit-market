namespace Orbit.Modules.Ordering.Contracts.IntegrationEvents;

public sealed record ReturnWindowClosedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid SubOrderId,
    Guid OrderGroupId,
    Guid StoreId,
    long TotalMinorUnits,
    string CurrencyCode);
