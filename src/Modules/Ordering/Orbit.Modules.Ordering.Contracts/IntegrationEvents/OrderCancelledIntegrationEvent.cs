namespace Orbit.Modules.Ordering.Contracts.IntegrationEvents;

public sealed record OrderCancelledIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid SubOrderId,
    Guid OrderGroupId,
    Guid BuyerId,
    Guid StoreId,
    long RefundableMinorUnits,
    string CurrencyCode,
    string Reason);
