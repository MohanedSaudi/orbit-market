namespace Orbit.Modules.Identity.Contracts.IntegrationEvents;

public sealed record UserSuspendedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid UserId,
    string Reason);
