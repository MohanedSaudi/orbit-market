using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Application.Security.RaiseSecurityIncident;
using Orbit.Modules.Identity.Application.Security.RecordAccountLocked;
using Orbit.Modules.Identity.Application.Security.RecordMfaEnrolled;
using Orbit.Modules.Identity.Application.Security.RecordPasswordChanged;
using Orbit.Modules.Identity.Application.UserProfiles.RegisterUserProfile;
using Orbit.Modules.Identity.Application.UserProfiles.VerifyEmail;

namespace Orbit.Modules.Identity.Application.UserProfiles.ProcessKeycloakWebhook;

internal enum WebhookProcessOutcome
{
    Processed = 1,
    Duplicate = 2,
    Ignored = 3,
}

internal sealed record ProcessKeycloakWebhookCommand(KeycloakWebhookEnvelope Envelope) : ICommand<WebhookProcessOutcome>;

internal sealed class ProcessKeycloakWebhookCommandHandler(
    IKeycloakWebhookValidator webhookValidator,
    IKeycloakEventMapper eventMapper,
    IRequestHandler<RegisterUserProfileCommand, Result<RegisterUserProfileResponse>> registerHandler,
    IRequestHandler<VerifyEmailCommand, Result> verifyEmailHandler,
    IRequestHandler<RaiseSecurityIncidentCommand, Result<Guid>> raiseSecurityIncidentHandler,
    IRequestHandler<RecordPasswordChangedCommand, Result> recordPasswordChangedHandler,
    IRequestHandler<RecordMfaEnrolledCommand, Result> recordMfaEnrolledHandler,
    IRequestHandler<RecordAccountLockedCommand, Result<Guid>> recordAccountLockedHandler,
    ILogger<ProcessKeycloakWebhookCommandHandler> logger) : ICommandHandler<ProcessKeycloakWebhookCommand, WebhookProcessOutcome>
{
    public async Task<Result<WebhookProcessOutcome>> HandleAsync(
        ProcessKeycloakWebhookCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        KeycloakWebhookEnvelope envelope = request.Envelope;

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.process_keycloak_webhook");
        activity?.SetTag("orbit.identity.webhook.event_type", envelope.EventType);
        activity?.SetTag("orbit.identity.webhook.event_id", envelope.EventId.ToString("D"));

        bool acquired = await webhookValidator
            .TryAcquireEventAsync(envelope, cancellationToken)
            .ConfigureAwait(false);

        if (!acquired)
        {
            RecordOutcome(envelope, "duplicate");
            return Result.Success(WebhookProcessOutcome.Duplicate);
        }

        IBaseCommand? mappedCommand = eventMapper.MapToCommand(envelope);
        if (mappedCommand is null)
        {
            RecordOutcome(envelope, "ignored");
            return Result.Success(WebhookProcessOutcome.Ignored);
        }

        Result commandResult = mappedCommand switch
        {
            RegisterUserProfileCommand registerCmd => await registerHandler
                .HandleAsync(registerCmd, cancellationToken)
                .ConfigureAwait(false),
            VerifyEmailCommand verifyCmd => await verifyEmailHandler
                .HandleAsync(verifyCmd, cancellationToken)
                .ConfigureAwait(false),
            RaiseSecurityIncidentCommand incidentCmd => await raiseSecurityIncidentHandler
                .HandleAsync(incidentCmd, cancellationToken)
                .ConfigureAwait(false),
            RecordPasswordChangedCommand passwordChangedCmd => await recordPasswordChangedHandler
                .HandleAsync(passwordChangedCmd, cancellationToken)
                .ConfigureAwait(false),
            RecordMfaEnrolledCommand mfaEnrolledCmd => await recordMfaEnrolledHandler
                .HandleAsync(mfaEnrolledCmd, cancellationToken)
                .ConfigureAwait(false),
            RecordAccountLockedCommand accountLockedCmd => await recordAccountLockedHandler
                .HandleAsync(accountLockedCmd, cancellationToken)
                .ConfigureAwait(false),
            _ => Result.Success()
        };

        if (commandResult.IsFailure)
        {
            return commandResult.Error;
        }

        RecordOutcome(envelope, "processed");
        return Result.Success(WebhookProcessOutcome.Processed);
    }

    private void RecordOutcome(KeycloakWebhookEnvelope envelope, string outcome)
    {
        IdentityTelemetry.Webhooks.Add(
            1,
            new KeyValuePair<string, object?>("outcome", outcome),
            new KeyValuePair<string, object?>("event_type", envelope.EventType));
        IdentityLog.WebhookProcessed(logger, envelope.EventId, envelope.EventType, outcome);
    }
}
