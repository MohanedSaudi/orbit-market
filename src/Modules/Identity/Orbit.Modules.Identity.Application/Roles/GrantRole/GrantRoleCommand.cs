using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Identity.Application.Roles.GrantRole;

internal sealed record GrantRoleCommand(
    Guid UserId,
    string RoleName) : ICommand;
