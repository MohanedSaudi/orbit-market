using System.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Application.Sessions;
using Orbit.Modules.Identity.Domain.Security;
using Orbit.Modules.Identity.Domain.Sessions;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.Security.RecordPasswordChanged;

internal sealed class RecordPasswordChangedCommandHandler(
    IUserProfileRepository userProfileRepository,
    IUserSessionRepository userSessionRepository,
    ISecurityIncidentRepository securityIncidentRepository,
    IKeycloakSessionClient keycloakSessionClient,
    ISessionRevocationStore sessionRevocationStore,
    INotBeforeStore notBeforeStore,
    IOptions<SessionRevocationOptions> options,
    TimeProvider timeProvider,
    ILogger<RecordPasswordChangedCommandHandler> logger) : ICommandHandler<RecordPasswordChangedCommand>
{
    private const string RevocationReason = "PasswordChanged";

    public async Task<Result> HandleAsync(
        RecordPasswordChangedCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.record_password_changed");

        UserProfile? profile = await userProfileRepository
            .GetByKeycloakSubjectIdAsync(request.KeycloakSubjectId.Trim(), cancellationToken)
            .ConfigureAwait(false);
        if (profile is null)
        {
            return SecurityApplicationErrors.UserProfileNotFound;
        }

        string? currentSid = string.IsNullOrWhiteSpace(request.CurrentKeycloakSessionId)
            ? null
            : request.CurrentKeycloakSessionId.Trim();

        IReadOnlyList<UserSession> activeSessions = await userSessionRepository
            .GetActiveByUserIdAsync(profile.Id, cancellationToken)
            .ConfigureAwait(false);

        SessionRevocationOptions cfg = options.Value;
        List<string> revokedSids = [];

        foreach (UserSession session in activeSessions)
        {
            if (currentSid is not null &&
                string.Equals(session.KeycloakSessionId, currentSid, StringComparison.Ordinal))
            {
                continue;
            }

            if (session.Revoke(RevocationReason, timeProvider).IsSuccess)
            {
                revokedSids.Add(session.KeycloakSessionId);
            }
        }

        if (currentSid is null)
        {
            await notBeforeStore
                .SetNotBeforeAsync(profile.KeycloakSubjectId, timeProvider.GetUtcNow(), cfg.NotBeforeTtl, cancellationToken)
                .ConfigureAwait(false);

            Result logoutResult = await keycloakSessionClient
                .LogoutUserAsync(profile.KeycloakSubjectId, cancellationToken)
                .ConfigureAwait(false);
            if (logoutResult.IsFailure)
            {
                IdentityLog.KeycloakSyncFailed(logger, profile.Id.Value, "password_changed_logout_user", logoutResult.Error.Code);
            }
        }
        else
        {
            foreach (string sid in revokedSids)
            {
                Result revokeResult = await keycloakSessionClient
                    .RevokeSessionAsync(sid, cancellationToken)
                    .ConfigureAwait(false);
                if (revokeResult.IsFailure)
                {
                    IdentityLog.KeycloakSyncFailed(logger, profile.Id.Value, "password_changed_revoke_session", revokeResult.Error.Code);
                }
            }
        }

        if (revokedSids.Count > 0)
        {
            await sessionRevocationStore
                .RevokeSessionsAsync(revokedSids, cfg.SidRevocationTtl, cancellationToken)
                .ConfigureAwait(false);
        }

        Result<SecurityIncident> recordResult = SecurityIncident.RecordPasswordChanged(
            profile.Id,
            request.IpAddress,
            timeProvider);
        if (recordResult.IsFailure)
        {
            return recordResult.Error;
        }

        await securityIncidentRepository
            .AddAsync(recordResult.Value, cancellationToken)
            .ConfigureAwait(false);

        if (revokedSids.Count > 0 || currentSid is null)
        {
            IdentityTelemetry.Revocations.Add(
                Math.Max(1, revokedSids.Count),
                new KeyValuePair<string, object?>("source", "password_changed"),
                new KeyValuePair<string, object?>("outcome", "revoked"));
        }

        IdentityTelemetry.SecurityEvents.Add(
            1,
            new KeyValuePair<string, object?>("event_type", SecurityEventTypes.PasswordChanged));
        IdentityLog.PasswordChangedRecorded(logger, profile.Id.Value, revokedSids.Count);

        return Result.Success();
    }
}
