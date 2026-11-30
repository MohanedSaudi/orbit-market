using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Domain.Sessions.Events;

internal sealed record SessionRevokedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    UserSessionId SessionId,
    UserId UserId,
    string KeycloakSessionId,
    string Reason) : DomainEvent(EventId, OccurredAt);
