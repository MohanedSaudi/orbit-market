namespace Orbit.Modules.Reviews.Contracts.IntegrationEvents;

public sealed record ReviewRejectedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ReviewId,
    Guid ProductId,
    Guid BuyerId,
    string Reason);
