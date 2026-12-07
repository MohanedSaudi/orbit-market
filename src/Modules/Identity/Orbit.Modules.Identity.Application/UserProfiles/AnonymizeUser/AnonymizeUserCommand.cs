using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Identity.Application.UserProfiles.AnonymizeUser;

internal sealed record AnonymizeUserCommand(Guid UserId) : ICommand;
