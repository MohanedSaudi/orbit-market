namespace Orbit.Modules.Reviews.Contracts.IntegrationEvents;

public sealed record ReviewPublishedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ReviewId,
    Guid ProductId,
    Guid StoreId,
    int Rating);
