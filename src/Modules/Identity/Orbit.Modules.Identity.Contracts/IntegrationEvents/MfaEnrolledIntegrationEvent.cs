namespace Orbit.Modules.Identity.Contracts.IntegrationEvents;

public sealed record MfaEnrolledIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid UserId,
    string FactorType);
