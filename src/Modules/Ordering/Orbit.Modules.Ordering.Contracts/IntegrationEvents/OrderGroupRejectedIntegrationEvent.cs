namespace Orbit.Modules.Ordering.Contracts.IntegrationEvents;

public sealed record OrderGroupRejectedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid OrderGroupId,
    Guid BuyerId,
    bool IsExpired,
    string Reason);
