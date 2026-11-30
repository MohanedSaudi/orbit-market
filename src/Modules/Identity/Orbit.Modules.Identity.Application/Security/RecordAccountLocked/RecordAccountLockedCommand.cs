using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Identity.Application.Security.RecordAccountLocked;

internal sealed record RecordAccountLockedCommand(
    string KeycloakSubjectId,
    string Reason,
    string? IpAddress = null) : ICommand<Guid>;
