namespace Orbit.Modules.Reviews.Contracts.IntegrationEvents;

public sealed record ReviewSubmittedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ReviewId,
    Guid ProductId,
    Guid StoreId,
    Guid BuyerId,
    int Rating);
