namespace Orbit.Modules.Ordering.Contracts.IntegrationEvents;

public sealed record LineCancelledIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid SubOrderId,
    Guid OrderGroupId,
    Guid OrderLineId,
    Guid StoreId,
    Guid SkuId,
    int Quantity,
    long LineNetMinorUnits,
    string CurrencyCode,
    string Reason);
