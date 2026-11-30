using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Identity.Application.Roles.RevokeRole;

internal sealed record RevokeRoleCommand(
    Guid UserId,
    string RoleName,
    string Reason) : ICommand;
