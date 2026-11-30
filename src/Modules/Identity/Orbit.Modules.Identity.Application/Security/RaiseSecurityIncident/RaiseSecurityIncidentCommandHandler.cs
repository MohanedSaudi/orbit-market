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

namespace Orbit.Modules.Identity.Application.Security.RaiseSecurityIncident;

internal sealed class RaiseSecurityIncidentCommandHandler(
    IUserProfileRepository userProfileRepository,
    IUserSessionRepository userSessionRepository,
    ISecurityIncidentRepository securityIncidentRepository,
    IKeycloakSessionClient keycloakSessionClient,
    ISessionRevocationStore sessionRevocationStore,
    INotBeforeStore notBeforeStore,
    IOptions<SessionRevocationOptions> options,
    TimeProvider timeProvider,
    ILogger<RaiseSecurityIncidentCommandHandler> logger) : ICommandHandler<RaiseSecurityIncidentCommand, Guid>
{
    private const string ReuseRevocationReason = "RefreshTokenReuseDetected";

    public async Task<Result<Guid>> HandleAsync(
        RaiseSecurityIncidentCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.raise_security_incident");
        activity?.SetTag("orbit.identity.security.event_type", request.EventType);
        activity?.SetTag("orbit.identity.security.severity", request.Severity.ToString());

        UserProfile? profile = await userProfileRepository
            .GetByKeycloakSubjectIdAsync(request.KeycloakSubjectId.Trim(), cancellationToken)
            .ConfigureAwait(false);
        if (profile is null)
        {
            return SecurityApplicationErrors.UserProfileNotFound;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        UserSessionId? sessionId = null;

        if (string.Equals(request.EventType.Trim(), SecurityEventTypes.RefreshTokenReuse, StringComparison.OrdinalIgnoreCase))
        {
            sessionId = await RevokeCompromisedSessionAsync(
                profile,
                request.KeycloakSessionId,
                now,
                cancellationToken).ConfigureAwait(false);
        }
        else if (!string.IsNullOrWhiteSpace(request.KeycloakSessionId))
        {
            UserSession? session = await userSessionRepository
                .GetByKeycloakSessionIdAsync(request.KeycloakSessionId.Trim(), cancellationToken)
                .ConfigureAwait(false);
            sessionId = session?.Id;
        }

        Result<SecurityEvent> eventResult = SecurityEvent.Create(
            request.EventType,
            request.Summary,
            request.IpAddress,
            request.UserAgent,
            now);
        if (eventResult.IsFailure)
        {
            return eventResult.Error;
        }

        Result<SecurityIncident> incidentResult = SecurityIncident.Raise(
            profile.Id,
            request.Severity,
            eventResult.Value,
            timeProvider,
            sessionId);
        if (incidentResult.IsFailure)
        {
            return incidentResult.Error;
        }

        SecurityIncident incident = incidentResult.Value;
        await securityIncidentRepository
            .AddAsync(incident, cancellationToken)
            .ConfigureAwait(false);

        IdentityTelemetry.SecurityIncidents.Add(
            1,
            new KeyValuePair<string, object?>("event_type", incident.Event.EventType),
            new KeyValuePair<string, object?>("severity", incident.Severity.ToString()));
        IdentityLog.SecurityIncidentRaised(
            logger,
            incident.Id.Value,
            profile.Id.Value,
            incident.Event.EventType,
            incident.Severity.ToString());

        return Result.Success(incident.Id.Value);
    }

    private async Task<UserSessionId?> RevokeCompromisedSessionAsync(
        UserProfile profile,
        string? rawKeycloakSessionId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        SessionRevocationOptions cfg = options.Value;
        string? sid = string.IsNullOrWhiteSpace(rawKeycloakSessionId) ? null : rawKeycloakSessionId.Trim();

        if (sid is not null)
        {
            await sessionRevocationStore
                .RevokeSessionAsync(sid, cfg.SidRevocationTtl, cancellationToken)
                .ConfigureAwait(false);

            Result keycloakResult = await keycloakSessionClient
                .RevokeSessionAsync(sid, cancellationToken)
                .ConfigureAwait(false);
            if (keycloakResult.IsFailure)
            {
                // Keycloak may have already terminated the session upon reuse detection; continue with DB + incident recording.
                IdentityLog.KeycloakSyncFailed(logger, profile.Id.Value, "reuse_revoke_session", keycloakResult.Error.Code);
            }

            UserSession? session = await userSessionRepository
                .GetByKeycloakSessionIdAsync(sid, cancellationToken)
                .ConfigureAwait(false);

            if (session is not null && session.Status == SessionStatus.Active)
            {
                _ = session.Revoke(ReuseRevocationReason, timeProvider);
                IdentityLog.SessionRevoked(logger, session.Id.Value, profile.Id.Value, ReuseRevocationReason);
            }

            IdentityTelemetry.Revocations.Add(
                1,
                new KeyValuePair<string, object?>("source", "refresh_token_reuse"),
                new KeyValuePair<string, object?>("outcome", "revoked"));

            return session?.Id;
        }

        // Without a specific sid, neutralize all active sessions for the user via NotBeforeStore + DB revocation.
        await notBeforeStore
            .SetNotBeforeAsync(profile.KeycloakSubjectId, now, cfg.NotBeforeTtl, cancellationToken)
            .ConfigureAwait(false);

        Result logoutResult = await keycloakSessionClient
            .LogoutUserAsync(profile.KeycloakSubjectId, cancellationToken)
            .ConfigureAwait(false);
        if (logoutResult.IsFailure)
        {
            IdentityLog.KeycloakSyncFailed(logger, profile.Id.Value, "reuse_logout_user", logoutResult.Error.Code);
        }

        IReadOnlyList<UserSession> activeSessions = await userSessionRepository
            .GetActiveByUserIdAsync(profile.Id, cancellationToken)
            .ConfigureAwait(false);

        List<string> revokedSids = new(activeSessions.Count);
        foreach (UserSession session in activeSessions)
        {
            if (session.Revoke(ReuseRevocationReason, timeProvider).IsSuccess)
            {
                revokedSids.Add(session.KeycloakSessionId);
            }
        }

        if (revokedSids.Count > 0)
        {
            await sessionRevocationStore
                .RevokeSessionsAsync(revokedSids, cfg.SidRevocationTtl, cancellationToken)
                .ConfigureAwait(false);
        }

        IdentityTelemetry.Revocations.Add(
            Math.Max(1, revokedSids.Count),
            new KeyValuePair<string, object?>("source", "refresh_token_reuse"),
            new KeyValuePair<string, object?>("outcome", "revoked"));
        IdentityLog.AllSessionsRevoked(logger, profile.Id.Value, revokedSids.Count, ReuseRevocationReason);

        return null;
    }
}
