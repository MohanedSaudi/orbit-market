using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Identity.Application.Security.RecordPasswordChanged;

internal sealed record RecordPasswordChangedCommand(
    string KeycloakSubjectId,
    string? CurrentKeycloakSessionId = null,
    string? IpAddress = null) : ICommand;
