using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Domain.UserProfiles.Events;

internal sealed record UserAnonymizedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    UserId UserId) : DomainEvent(EventId, OccurredAt);
