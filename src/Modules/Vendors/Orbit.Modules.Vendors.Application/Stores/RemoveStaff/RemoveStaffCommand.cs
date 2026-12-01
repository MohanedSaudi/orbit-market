using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Vendors.Application.Stores.RemoveStaff;

internal sealed record RemoveStaffCommand(
    Guid StoreId,
    Guid MemberId,
    Guid ActorUserId) : ICommand;
