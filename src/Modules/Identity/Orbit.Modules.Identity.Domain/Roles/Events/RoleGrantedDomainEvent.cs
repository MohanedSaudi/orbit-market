using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Domain.Roles.Events;

internal sealed record RoleGrantedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    UserId UserId,
    string RoleName) : DomainEvent(EventId, OccurredAt);
