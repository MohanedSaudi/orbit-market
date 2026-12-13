namespace Orbit.Modules.Ordering.Contracts.IntegrationEvents;

public sealed record ReturnApprovedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ReturnRequestId,
    Guid SubOrderId,
    Guid OrderGroupId,
    Guid BuyerId,
    Guid StoreId,
    Guid ApprovedByUserId);
