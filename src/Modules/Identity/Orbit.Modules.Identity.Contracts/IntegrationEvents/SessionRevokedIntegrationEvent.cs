namespace Orbit.Modules.Identity.Contracts.IntegrationEvents;

public sealed record SessionRevokedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid SessionId,
    Guid UserId,
    string KeycloakSessionId,
    string Reason);
