using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Identity.Application.Roles.SuspendUser;

internal sealed record SuspendUserCommand(
    Guid UserId,
    string Reason) : ICommand;
