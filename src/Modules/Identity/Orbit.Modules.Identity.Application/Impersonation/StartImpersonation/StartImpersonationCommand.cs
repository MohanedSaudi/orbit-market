using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Identity.Application.Impersonation.StartImpersonation;

internal sealed record StartImpersonationCommand(
    string ActorSubjectId,
    Guid TargetUserId,
    string? Reason,
    int? DurationMinutes,
    string? IpAddress,
    string? UserAgent) : ICommand<StartImpersonationResponse>;

internal sealed record StartImpersonationResponse(
    Guid ImpersonationId,
    Guid ActorUserId,
    string ActorSubjectId,
    Guid SubjectUserId,
    string SubjectKeycloakId,
    string? SubjectEmail,
    string? SubjectDisplayName,
    string Reason,
    DateTimeOffset StartedAt,
    DateTimeOffset ExpiresAt);
