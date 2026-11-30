using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Identity.Application.Roles.ReinstateUser;

internal sealed record ReinstateUserCommand(Guid UserId) : ICommand;
