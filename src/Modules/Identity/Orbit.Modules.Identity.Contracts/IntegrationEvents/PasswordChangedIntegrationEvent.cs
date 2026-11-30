namespace Orbit.Modules.Identity.Contracts.IntegrationEvents;

public sealed record PasswordChangedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid UserId,
    string? IpAddress);
