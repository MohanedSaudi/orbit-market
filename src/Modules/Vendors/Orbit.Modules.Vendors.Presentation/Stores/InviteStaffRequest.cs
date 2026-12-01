namespace Orbit.Modules.Vendors.Presentation.Stores;

internal sealed record InviteStaffRequest(
    string Email,
    Guid? InvitedUserId,
    string Role);

internal sealed record InviteStaffResponse(Guid MemberId);
