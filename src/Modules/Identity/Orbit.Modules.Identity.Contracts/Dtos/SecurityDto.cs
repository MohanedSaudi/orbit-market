namespace Orbit.Modules.Identity.Contracts.Dtos;

public sealed record SecurityEventDto(
    string EventType,
    string Summary,
    string? IpAddress,
    string? UserAgent,
    DateTimeOffset OccurredAt);

public sealed record SecurityIncidentDto(
    Guid IncidentId,
    Guid UserId,
    Guid? SessionId,
    string Severity,
    SecurityEventDto Event,
    DateTimeOffset OccurredAt,
    DateTimeOffset? ResolvedAt,
    string? ResolutionNote);
