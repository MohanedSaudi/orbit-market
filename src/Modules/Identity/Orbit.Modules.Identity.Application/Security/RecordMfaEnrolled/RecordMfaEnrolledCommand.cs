using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Identity.Application.Security.RecordMfaEnrolled;

internal sealed record RecordMfaEnrolledCommand(
    string KeycloakSubjectId,
    string FactorType,
    string? IpAddress = null,
    string? UserAgent = null) : ICommand;
