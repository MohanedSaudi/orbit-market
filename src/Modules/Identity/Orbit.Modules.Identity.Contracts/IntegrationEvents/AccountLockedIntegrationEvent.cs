namespace Orbit.Modules.Identity.Contracts.IntegrationEvents;

public sealed record AccountLockedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid UserId,
    string Reason,
    string? IpAddress);
