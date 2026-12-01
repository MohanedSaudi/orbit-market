using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Vendors.Application.Stores.InviteStaff;

internal sealed record InviteStaffCommand(
    Guid StoreId,
    Guid ActorUserId,
    string Email,
    Guid? InvitedUserId,
    string Role) : ICommand<Guid>;
