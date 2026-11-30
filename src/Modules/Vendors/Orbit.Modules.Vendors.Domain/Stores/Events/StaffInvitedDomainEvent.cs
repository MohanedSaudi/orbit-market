using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Vendors.Domain.Stores.Events;

internal sealed record StaffInvitedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    StoreId StoreId,
    Guid? InvitedUserId,
    string Email,
    string RoleName) : DomainEvent(EventId, OccurredAt);
