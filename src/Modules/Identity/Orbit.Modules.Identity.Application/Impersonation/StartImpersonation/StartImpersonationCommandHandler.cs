using System.Diagnostics;
using System.Globalization;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Domain.Roles;
using Orbit.Modules.Identity.Domain.Security;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.Impersonation.StartImpersonation;

internal sealed class StartImpersonationCommandHandler(
    IUserProfileRepository userProfileRepository,
    IRoleAssignmentRepository roleAssignmentRepository,
    ISecurityIncidentRepository securityIncidentRepository,
    IOptions<ImpersonationOptions> options,
    TimeProvider timeProvider,
    ILogger<StartImpersonationCommandHandler> logger) : ICommandHandler<StartImpersonationCommand, StartImpersonationResponse>
{
    private const int MaxAuditSummaryLength = 500;

    public async Task<Result<StartImpersonationResponse>> HandleAsync(
        StartImpersonationCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.start_impersonation");
        activity?.SetTag("orbit.impersonation.actor_id", request.ActorSubjectId);
        activity?.SetTag("orbit.impersonation.target_user_id", request.TargetUserId);

        ImpersonationOptions cfg = options.Value;
        int maxMinutes = Math.Clamp(cfg.MaxDurationMinutes, 1, ImpersonationOptions.AbsoluteMaxDurationMinutes);
        int defaultMinutes = Math.Clamp(cfg.DefaultDurationMinutes, 1, maxMinutes);
        int durationMinutes = request.DurationMinutes ?? defaultMinutes;
        if (durationMinutes < 1 || durationMinutes > maxMinutes)
        {
            return ImpersonationErrors.InvalidDuration(maxMinutes);
        }

        string trimmedReason = request.Reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length == 0)
        {
            return ImpersonationErrors.ReasonRequired;
        }

        UserProfile? actor = await userProfileRepository
            .GetByKeycloakSubjectIdAsync(request.ActorSubjectId.Trim(), cancellationToken)
            .ConfigureAwait(false);
        if (actor is null)
        {
            return ImpersonationErrors.ActorNotFound;
        }

        RoleAssignment? actorRoles = await roleAssignmentRepository
            .GetByUserIdAsync(actor.Id, cancellationToken)
            .ConfigureAwait(false);
        if (actor.Status != UserProfileStatus.Active || actorRoles?.IsSuspended == true)
        {
            return ImpersonationErrors.ActorSuspended;
        }

        UserProfile? target = await userProfileRepository
            .GetByIdAsync(UserId.From(request.TargetUserId), cancellationToken)
            .ConfigureAwait(false);
        if (target is null)
        {
            return ImpersonationErrors.TargetNotFound;
        }

        if (actor.Id == target.Id)
        {
            return ImpersonationErrors.SelfImpersonationForbidden;
        }

        if (target.Status == UserProfileStatus.Anonymized)
        {
            return ImpersonationErrors.TargetAnonymized;
        }

        RoleAssignment? targetRoles = await roleAssignmentRepository
            .GetByUserIdAsync(target.Id, cancellationToken)
            .ConfigureAwait(false);
        if (targetRoles is not null && targetRoles.Roles.Any(static role => role != RoleName.Buyer))
        {
            IdentityTelemetry.Impersonations.Add(
                1,
                new KeyValuePair<string, object?>("action", "start"),
                new KeyValuePair<string, object?>("outcome", "forbidden_target"));
            return ImpersonationErrors.TargetNotBuyer;
        }

        DateTimeOffset startedAt = timeProvider.GetUtcNow();
        DateTimeOffset expiresAt = startedAt.AddMinutes(durationMinutes);
        Guid impersonationId = StronglyTypedId.NewGuid(timeProvider);

        string summary = FormatAuditSummary(
            impersonationId,
            actor.KeycloakSubjectId,
            target.KeycloakSubjectId,
            expiresAt,
            trimmedReason);

        Result<SecurityEvent> auditEvent = SecurityEvent.Create(
            ImpersonationErrors.EventTypeStarted,
            summary,
            request.IpAddress,
            request.UserAgent,
            startedAt);
        if (auditEvent.IsFailure)
        {
            return auditEvent.Error;
        }

        Result<SecurityIncident> incidentResult = SecurityIncident.Raise(
            target.Id,
            IncidentSeverity.Medium,
            auditEvent.Value,
            timeProvider);
        if (incidentResult.IsFailure)
        {
            return incidentResult.Error;
        }

        await securityIncidentRepository
            .AddAsync(incidentResult.Value, cancellationToken)
            .ConfigureAwait(false);

        activity?.SetTag("orbit.impersonation.id", impersonationId);
        activity?.SetTag("orbit.impersonation.subject_id", target.KeycloakSubjectId);

        IdentityTelemetry.Impersonations.Add(
            1,
            new KeyValuePair<string, object?>("action", "start"),
            new KeyValuePair<string, object?>("outcome", "started"));
        IdentityLog.ImpersonationStarted(
            logger,
            impersonationId,
            actor.KeycloakSubjectId,
            target.KeycloakSubjectId,
            expiresAt);

        return Result.Success(new StartImpersonationResponse(
            impersonationId,
            actor.Id.Value,
            actor.KeycloakSubjectId,
            target.Id.Value,
            target.KeycloakSubjectId,
            target.Email?.Value,
            target.DisplayName,
            trimmedReason,
            startedAt,
            expiresAt));
    }

    private static string FormatAuditSummary(
        Guid impersonationId,
        string actorId,
        string subjectId,
        DateTimeOffset expiresAt,
        string reason)
    {
        string prefix = string.Create(
            CultureInfo.InvariantCulture,
            $"impersonation_id={impersonationId:D} actor_id={actorId} subject_id={subjectId} expires_at={expiresAt:O} reason=");

        int available = MaxAuditSummaryLength - prefix.Length;
        if (available <= 0)
        {
            return prefix[..MaxAuditSummaryLength];
        }

        return reason.Length <= available
            ? prefix + reason
            : prefix + reason[..available];
    }
}
