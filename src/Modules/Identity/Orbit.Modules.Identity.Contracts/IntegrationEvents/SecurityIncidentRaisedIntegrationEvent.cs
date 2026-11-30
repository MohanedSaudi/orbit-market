namespace Orbit.Modules.Identity.Contracts.IntegrationEvents;

public sealed record SecurityIncidentRaisedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid IncidentId,
    Guid UserId,
    Guid? SessionId,
    string Severity,
    string EventType,
    string Summary);
