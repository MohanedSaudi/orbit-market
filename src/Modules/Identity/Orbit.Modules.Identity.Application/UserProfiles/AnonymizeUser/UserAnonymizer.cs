using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Application.Roles;
using Orbit.Modules.Identity.Application.Sessions;
using Orbit.Modules.Identity.Domain.Security;
using Orbit.Modules.Identity.Domain.Sessions;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.UserProfiles.AnonymizeUser;

internal static class UserAnonymizer
{
    private const string AnonymizedRevocationReason = "AccountAnonymized";

    public static async Task<Result> AnonymizeAsync(
        UserId userId,
        IUserProfileRepository userProfileRepository,
        IUserSessionRepository userSessionRepository,
        ISecurityIncidentRepository securityIncidentRepository,
        IKeycloakSessionClient keycloakSessionClient,
        IKeycloakRoleSynchronizer keycloakRoleSynchronizer,
        ISessionRevocationStore sessionRevocationStore,
        INotBeforeStore notBeforeStore,
        SessionRevocationOptions revocationOptions,
        TimeProvider timeProvider,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        UserProfile? profile = await userProfileRepository
            .GetByIdAsync(userId, cancellationToken)
            .ConfigureAwait(false);
        if (profile is null)
        {
            return UserProfileApplicationErrors.NotFound;
        }

        Result anonymizeResult = profile.Anonymize(timeProvider);
        if (anonymizeResult.IsFailure)
        {
            return anonymizeResult;
        }

        string subjectId = profile.KeycloakSubjectId;

        Result logoutResult = await keycloakSessionClient
            .LogoutUserAsync(subjectId, cancellationToken)
            .ConfigureAwait(false);
        if (logoutResult.IsFailure && logoutResult.Error != RoleApplicationErrors.KeycloakUserNotFound)
        {
            IdentityLog.KeycloakSyncFailed(logger, profile.Id.Value, "logout_user", logoutResult.Error.Code);
            return logoutResult;
        }

        Result disableResult = await keycloakRoleSynchronizer
            .DisableUserAsync(subjectId, cancellationToken)
            .ConfigureAwait(false);
        if (disableResult.IsFailure && disableResult.Error != RoleApplicationErrors.KeycloakUserNotFound)
        {
            IdentityLog.KeycloakSyncFailed(logger, profile.Id.Value, "disable_user", disableResult.Error.Code);
            return disableResult;
        }

        IReadOnlyList<UserSession> allSessions = await userSessionRepository
            .GetAllByUserIdAsync(profile.Id, cancellationToken)
            .ConfigureAwait(false);

        List<string> revokedSids = new(allSessions.Count);
        foreach (UserSession session in allSessions)
        {
            if (session.Status == SessionStatus.Active
                && session.Revoke(AnonymizedRevocationReason, timeProvider).IsSuccess)
            {
                revokedSids.Add(session.KeycloakSessionId);
            }

            session.ScrubPii();
        }

        IReadOnlyList<SecurityIncident> incidents = await securityIncidentRepository
            .GetByUserIdAsync(profile.Id, cancellationToken)
            .ConfigureAwait(false);
        foreach (SecurityIncident incident in incidents)
        {
            incident.ScrubPii();
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        await notBeforeStore
            .SetNotBeforeAsync(subjectId, now, revocationOptions.NotBeforeTtl, cancellationToken)
            .ConfigureAwait(false);

        if (revokedSids.Count > 0)
        {
            await sessionRevocationStore
                .RevokeSessionsAsync(revokedSids, revocationOptions.SidRevocationTtl, cancellationToken)
                .ConfigureAwait(false);
        }

        IdentityTelemetry.Revocations.Add(
            Math.Max(1, revokedSids.Count),
            new KeyValuePair<string, object?>("source", "account_anonymized"),
            new KeyValuePair<string, object?>("outcome", "revoked"));
        IdentityTelemetry.UserAnonymizations.Add(
            1,
            new KeyValuePair<string, object?>("outcome", "anonymized"));
        IdentityLog.UserAnonymized(logger, profile.Id.Value, revokedSids.Count);

        return Result.Success();
    }
}
