namespace Orbit.Modules.Identity.Contracts.IntegrationEvents;

public sealed record UserAnonymizedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid UserId);
