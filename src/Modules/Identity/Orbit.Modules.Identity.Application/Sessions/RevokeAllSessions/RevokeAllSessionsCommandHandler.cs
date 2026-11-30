using System.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Domain.Sessions;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.Sessions.RevokeAllSessions;

internal sealed class RevokeAllSessionsCommandHandler(
    IUserProfileRepository userProfileRepository,
    IUserSessionRepository userSessionRepository,
    IKeycloakSessionClient keycloakSessionClient,
    ISessionRevocationStore sessionRevocationStore,
    INotBeforeStore notBeforeStore,
    IOptions<SessionRevocationOptions> options,
    TimeProvider timeProvider,
    ILogger<RevokeAllSessionsCommandHandler> logger) : ICommandHandler<RevokeAllSessionsCommand>
{
    private const string DefaultReason = "UserRevokedAll";

    public async Task<Result> HandleAsync(RevokeAllSessionsCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.revoke_all_sessions");

        UserProfile? profile = await userProfileRepository
            .GetByKeycloakSubjectIdAsync(request.ActorKeycloakSubjectId.Trim(), cancellationToken)
            .ConfigureAwait(false);
        if (profile is null)
        {
            return SessionApplicationErrors.UserProfileNotFound;
        }

        Result logoutResult = await keycloakSessionClient
            .LogoutUserAsync(profile.KeycloakSubjectId, cancellationToken)
            .ConfigureAwait(false);
        if (logoutResult.IsFailure)
        {
            IdentityTelemetry.Revocations.Add(
                1,
                new KeyValuePair<string, object?>("source", "user_revoke_all"),
                new KeyValuePair<string, object?>("outcome", "keycloak_failed"));
            IdentityLog.KeycloakSyncFailed(logger, profile.Id.Value, "logout_user", logoutResult.Error.Code);
            return logoutResult;
        }

        IReadOnlyList<UserSession> activeSessions = await userSessionRepository
            .GetActiveByUserIdAsync(profile.Id, cancellationToken)
            .ConfigureAwait(false);

        string reason = string.IsNullOrWhiteSpace(request.Reason) ? DefaultReason : request.Reason.Trim();
        List<string> revokedSids = new(activeSessions.Count);

        foreach (UserSession session in activeSessions)
        {
            Result revokeResult = session.Revoke(reason, timeProvider);
            if (revokeResult.IsSuccess)
            {
                revokedSids.Add(session.KeycloakSessionId);
            }
        }

        SessionRevocationOptions cfg = options.Value;
        DateTimeOffset now = timeProvider.GetUtcNow();

        await notBeforeStore
            .SetNotBeforeAsync(profile.KeycloakSubjectId, now, cfg.NotBeforeTtl, cancellationToken)
            .ConfigureAwait(false);

        if (revokedSids.Count > 0)
        {
            await sessionRevocationStore
                .RevokeSessionsAsync(revokedSids, cfg.SidRevocationTtl, cancellationToken)
                .ConfigureAwait(false);
        }

        IdentityTelemetry.Revocations.Add(
            Math.Max(1, revokedSids.Count),
            new KeyValuePair<string, object?>("source", "user_revoke_all"),
            new KeyValuePair<string, object?>("outcome", "revoked"));
        IdentityLog.AllSessionsRevoked(logger, profile.Id.Value, revokedSids.Count, reason);

        return Result.Success();
    }
}
