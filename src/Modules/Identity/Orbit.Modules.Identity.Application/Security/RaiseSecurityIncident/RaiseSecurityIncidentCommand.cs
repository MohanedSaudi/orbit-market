using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Identity.Domain.Security;

namespace Orbit.Modules.Identity.Application.Security.RaiseSecurityIncident;

internal sealed record RaiseSecurityIncidentCommand(
    string KeycloakSubjectId,
    string EventType,
    IncidentSeverity Severity,
    string Summary,
    string? KeycloakSessionId = null,
    string? IpAddress = null,
    string? UserAgent = null) : ICommand<Guid>;
