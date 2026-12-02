namespace Orbit.Modules.Ordering.Contracts.IntegrationEvents;

public sealed record CheckoutStartedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid OrderGroupId,
    Guid BuyerId,
    Guid CartId,
    DateTimeOffset ExpiresAt);
