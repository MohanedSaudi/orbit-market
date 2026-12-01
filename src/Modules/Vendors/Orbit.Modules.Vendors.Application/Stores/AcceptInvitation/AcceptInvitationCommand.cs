using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Vendors.Application.Stores.AcceptInvitation;

internal sealed record AcceptInvitationCommand(
    Guid StoreId,
    Guid MemberId,
    Guid UserId) : ICommand;
