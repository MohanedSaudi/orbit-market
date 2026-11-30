namespace Orbit.Modules.Identity.Contracts.IntegrationEvents;

public sealed record UserDeletionRequestedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid UserId,
    DateTimeOffset GraceEndsAt);
