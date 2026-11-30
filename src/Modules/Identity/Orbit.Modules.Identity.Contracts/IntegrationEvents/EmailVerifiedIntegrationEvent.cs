namespace Orbit.Modules.Identity.Contracts.IntegrationEvents;

public sealed record EmailVerifiedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid UserId,
    string Email);
