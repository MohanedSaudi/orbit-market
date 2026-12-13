namespace Orbit.Modules.Ordering.Contracts.IntegrationEvents;

public sealed record ReturnRejectedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ReturnRequestId,
    Guid SubOrderId,
    Guid OrderGroupId,
    Guid BuyerId,
    Guid StoreId,
    Guid RejectedByUserId,
    string RejectionReason);
