using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Domain.UserProfiles.Events;

internal sealed record EmailVerifiedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    UserId UserId,
    string Email) : DomainEvent(EventId, OccurredAt);
