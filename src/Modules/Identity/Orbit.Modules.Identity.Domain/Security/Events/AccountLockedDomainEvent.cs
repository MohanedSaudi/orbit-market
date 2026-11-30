using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Domain.Security.Events;

internal sealed record AccountLockedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    UserId UserId,
    string Reason,
    string? IpAddress) : DomainEvent(EventId, OccurredAt);
