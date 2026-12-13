namespace Orbit.Modules.Ordering.Contracts.IntegrationEvents;

public sealed record ReturnCompletedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ReturnRequestId,
    Guid SubOrderId,
    Guid OrderGroupId,
    Guid BuyerId,
    Guid StoreId,
    string Reason,
    long RefundMinorUnits,
    string CurrencyCode,
    string? ResolutionNote);
