namespace Orbit.Modules.Identity.Contracts.Dtos;

public sealed record UserSessionDto(
    Guid SessionId,
    Guid UserId,
    string KeycloakSessionId,
    string Status,
    string? DeviceInfo,
    string? IpAddress,
    DateTimeOffset StartedAt,
    DateTimeOffset? LastRotatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? RevokedAt);
