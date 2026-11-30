using System.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Domain.Sessions;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.Sessions.RevokeSession;

internal sealed class RevokeSessionCommandHandler(
    IUserProfileRepository userProfileRepository,
    IUserSessionRepository userSessionRepository,
    IKeycloakSessionClient keycloakSessionClient,
    ISessionRevocationStore sessionRevocationStore,
    IOptions<SessionRevocationOptions> options,
    TimeProvider timeProvider,
    ILogger<RevokeSessionCommandHandler> logger) : ICommandHandler<RevokeSessionCommand>
{
    private const string DefaultReason = "UserRevoked";

    public async Task<Result> HandleAsync(RevokeSessionCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.revoke_session");
        activity?.SetTag("orbit.identity.session_id", request.SessionId);

        UserProfile? profile = await userProfileRepository
            .GetByKeycloakSubjectIdAsync(request.ActorKeycloakSubjectId.Trim(), cancellationToken)
            .ConfigureAwait(false);
        if (profile is null)
        {
            return SessionApplicationErrors.UserProfileNotFound;
        }

        UserSession? session = await userSessionRepository
            .GetByIdAsync(UserSessionId.From(request.SessionId), cancellationToken)
            .ConfigureAwait(false);
        if (session is null)
        {
            return SessionApplicationErrors.SessionNotFound;
        }

        if (session.UserId != profile.Id)
        {
            IdentityTelemetry.Revocations.Add(
                1,
                new KeyValuePair<string, object?>("source", "user_revoke_session"),
                new KeyValuePair<string, object?>("outcome", "forbidden"));
            IdentityLog.SessionOwnershipViolation(logger, profile.Id.Value, session.Id.Value);
            return SessionApplicationErrors.SessionForbidden;
        }

        if (session.Status == SessionStatus.Revoked)
        {
            return SessionErrors.AlreadyRevoked;
        }

        Result keycloakResult = await keycloakSessionClient
            .RevokeSessionAsync(session.KeycloakSessionId, cancellationToken)
            .ConfigureAwait(false);
        if (keycloakResult.IsFailure)
        {
            IdentityTelemetry.Revocations.Add(
                1,
                new KeyValuePair<string, object?>("source", "user_revoke_session"),
                new KeyValuePair<string, object?>("outcome", "keycloak_failed"));
            IdentityLog.KeycloakSyncFailed(logger, profile.Id.Value, "revoke_session", keycloakResult.Error.Code);
            return keycloakResult;
        }

        string reason = string.IsNullOrWhiteSpace(request.Reason) ? DefaultReason : request.Reason.Trim();
        Result revokeResult = session.Revoke(reason, timeProvider);
        if (revokeResult.IsFailure)
        {
            return revokeResult;
        }

        await sessionRevocationStore
            .RevokeSessionAsync(session.KeycloakSessionId, options.Value.SidRevocationTtl, cancellationToken)
            .ConfigureAwait(false);

        IdentityTelemetry.Revocations.Add(
            1,
            new KeyValuePair<string, object?>("source", "user_revoke_session"),
            new KeyValuePair<string, object?>("outcome", "revoked"));
        IdentityLog.SessionRevoked(logger, session.Id.Value, profile.Id.Value, reason);

        return Result.Success();
    }
}
