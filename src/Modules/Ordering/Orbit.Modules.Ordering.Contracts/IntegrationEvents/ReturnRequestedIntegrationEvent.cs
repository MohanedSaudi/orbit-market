namespace Orbit.Modules.Ordering.Contracts.IntegrationEvents;

public sealed record ReturnRequestedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ReturnRequestId,
    Guid SubOrderId,
    Guid OrderGroupId,
    Guid BuyerId,
    Guid StoreId,
    string Reason,
    string? Details,
    IReadOnlyList<string> PhotoUrls);
