using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Domain.UserProfiles.Events;

internal sealed record UserDeletionRequestedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    UserId UserId,
    DateTimeOffset GraceEndsAt) : DomainEvent(EventId, OccurredAt);
