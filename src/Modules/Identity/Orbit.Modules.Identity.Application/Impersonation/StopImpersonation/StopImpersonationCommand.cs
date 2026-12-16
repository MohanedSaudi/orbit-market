using System.Diagnostics;
using System.Globalization;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Domain.Security;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.Impersonation.StopImpersonation;

internal sealed record StopImpersonationCommand(
    string ActorSubjectId,
    Guid ImpersonationId,
    Guid SubjectUserId,
    string? EndReason,
    string? IpAddress,
    string? UserAgent) : ICommand;

internal sealed class StopImpersonationCommandValidator : AbstractValidator<StopImpersonationCommand>
{
    public StopImpersonationCommandValidator()
    {
        RuleFor(x => x.ActorSubjectId)
            .NotEmpty()
            .WithErrorCode(ImpersonationErrors.ActorSubjectRequired.Code);

        RuleFor(x => x.ImpersonationId)
            .NotEmpty()
            .WithErrorCode(ImpersonationErrors.ImpersonationIdRequired.Code);

        RuleFor(x => x.SubjectUserId)
            .NotEmpty()
            .WithErrorCode(ImpersonationErrors.TargetUserIdRequired.Code);

        RuleFor(x => x.EndReason)
            .MaximumLength(500)
            .When(x => x.EndReason is not null);
    }
}

internal sealed class StopImpersonationCommandHandler(
    IUserProfileRepository userProfileRepository,
    ISecurityIncidentRepository securityIncidentRepository,
    TimeProvider timeProvider,
    ILogger<StopImpersonationCommandHandler> logger) : ICommandHandler<StopImpersonationCommand>
{
    private const int MaxAuditSummaryLength = 500;

    public async Task<Result> HandleAsync(StopImpersonationCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.stop_impersonation");
        activity?.SetTag("orbit.impersonation.id", request.ImpersonationId);
        activity?.SetTag("orbit.impersonation.actor_id", request.ActorSubjectId);

        UserProfile? target = await userProfileRepository
            .GetByIdAsync(UserId.From(request.SubjectUserId), cancellationToken)
            .ConfigureAwait(false);
        if (target is null)
        {
            return ImpersonationErrors.TargetNotFound;
        }

        DateTimeOffset endedAt = timeProvider.GetUtcNow();
        string actorId = request.ActorSubjectId.Trim();
        string reason = string.IsNullOrWhiteSpace(request.EndReason) ? "EndedByActor" : request.EndReason.Trim();
        string prefix = string.Create(
            CultureInfo.InvariantCulture,
            $"impersonation_id={request.ImpersonationId:D} actor_id={actorId} subject_id={target.KeycloakSubjectId} reason=");
        int available = MaxAuditSummaryLength - prefix.Length;
        string summary = available <= 0
            ? prefix[..MaxAuditSummaryLength]
            : reason.Length <= available ? prefix + reason : prefix + reason[..available];

        Result<SecurityEvent> auditEvent = SecurityEvent.Create(
            ImpersonationErrors.EventTypeEnded,
            summary,
            request.IpAddress,
            request.UserAgent,
            endedAt);
        if (auditEvent.IsFailure)
        {
            return auditEvent.Error;
        }

        Result<SecurityIncident> incidentResult = SecurityIncident.Raise(
            target.Id,
            IncidentSeverity.Low,
            auditEvent.Value,
            timeProvider);
        if (incidentResult.IsFailure)
        {
            return incidentResult.Error;
        }

        await securityIncidentRepository
            .AddAsync(incidentResult.Value, cancellationToken)
            .ConfigureAwait(false);

        activity?.SetTag("orbit.impersonation.subject_id", target.KeycloakSubjectId);

        IdentityTelemetry.Impersonations.Add(
            1,
            new KeyValuePair<string, object?>("action", "stop"),
            new KeyValuePair<string, object?>("outcome", "ended"));
        IdentityLog.ImpersonationEnded(logger, request.ImpersonationId, actorId, target.KeycloakSubjectId);

        return Result.Success();
    }
}
