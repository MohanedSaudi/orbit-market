using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Identity.Application.Sessions.HandleBackChannelLogout;

internal sealed record HandleBackChannelLogoutCommand(
    string? KeycloakSubjectId,
    string? KeycloakSessionId,
    string? TokenId) : ICommand;
