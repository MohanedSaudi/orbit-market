using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Identity.Application.Sessions.RevokeAllSessions;

internal sealed record RevokeAllSessionsCommand(
    string ActorKeycloakSubjectId,
    string? Reason = null) : ICommand;
