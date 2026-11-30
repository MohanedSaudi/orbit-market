using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Identity.Application.Sessions.RevokeSession;

internal sealed record RevokeSessionCommand(
    string ActorKeycloakSubjectId,
    Guid SessionId,
    string? Reason = null) : ICommand;
