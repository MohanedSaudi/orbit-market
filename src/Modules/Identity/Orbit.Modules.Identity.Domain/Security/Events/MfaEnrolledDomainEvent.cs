using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Domain.Security.Events;

internal sealed record MfaEnrolledDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    UserId UserId,
    string FactorType) : DomainEvent(EventId, OccurredAt);
