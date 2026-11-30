namespace Orbit.Modules.Identity.Application.IntegrationEventHandlers;

/// <summary>
/// Consumer-side contract stubs for Vendors integration events until Orbit.Modules.Vendors.Contracts is introduced in Sprint 2.
/// </summary>
internal static class VendorEventTypes
{
    public const string VendorApproved = "vendors.vendor-approved";
    public const string StaffInvited = "vendors.staff-invited";
}

internal sealed record VendorApprovedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid StoreId,
    Guid OwnerUserId);

internal sealed record StaffInvitedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid StoreId,
    Guid? InvitedUserId,
    string Email,
    string RoleName);
