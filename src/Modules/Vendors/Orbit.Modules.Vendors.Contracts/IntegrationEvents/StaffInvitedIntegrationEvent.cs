namespace Orbit.Modules.Vendors.Contracts.IntegrationEvents;

public sealed record StaffInvitedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid StoreId,
    Guid? InvitedUserId,
    string Email,
    string RoleName);
