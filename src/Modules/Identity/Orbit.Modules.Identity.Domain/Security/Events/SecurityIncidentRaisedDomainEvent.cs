using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Domain.Sessions;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Domain.Security.Events;

internal sealed record SecurityIncidentRaisedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    SecurityIncidentId IncidentId,
    UserId UserId,
    UserSessionId? SessionId,
    IncidentSeverity Severity,
    string EventType,
    string Summary) : DomainEvent(EventId, OccurredAt);
