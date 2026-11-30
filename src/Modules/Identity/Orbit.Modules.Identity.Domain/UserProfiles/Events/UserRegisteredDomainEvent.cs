using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Domain.UserProfiles.Events;

internal sealed record UserRegisteredDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    UserId UserId,
    string KeycloakSubjectId,
    string Email) : DomainEvent(EventId, OccurredAt);
