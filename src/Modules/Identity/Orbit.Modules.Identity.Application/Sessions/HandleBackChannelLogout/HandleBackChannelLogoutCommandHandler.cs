using System.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Domain.Sessions;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.Sessions.HandleBackChannelLogout;

internal sealed class HandleBackChannelLogoutCommandHandler(
    IUserProfileRepository userProfileRepository,
    IUserSessionRepository userSessionRepository,
    ISessionRevocationStore sessionRevocationStore,
    INotBeforeStore notBeforeStore,
    IOptions<SessionRevocationOptions> options,
    TimeProvider timeProvider,
    ILogger<HandleBackChannelLogoutCommandHandler> logger) : ICommandHandler<HandleBackChannelLogoutCommand>
{
    private const string BackChannelLogoutReason = "BackChannelLogout";

    public async Task<Result> HandleAsync(
        HandleBackChannelLogoutCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.backchannel_logout");

        SessionRevocationOptions cfg = options.Value;
        string? sid = string.IsNullOrWhiteSpace(request.KeycloakSessionId) ? null : request.KeycloakSessionId.Trim();
        string? sub = string.IsNullOrWhiteSpace(request.KeycloakSubjectId) ? null : request.KeycloakSubjectId.Trim();
        int revokedCount = 0;

        if (sid is not null)
        {
            await sessionRevocationStore
                .RevokeSessionAsync(sid, cfg.SidRevocationTtl, cancellationToken)
                .ConfigureAwait(false);

            UserSession? session = await userSessionRepository
                .GetByKeycloakSessionIdAsync(sid, cancellationToken)
                .ConfigureAwait(false);

            if (session is not null && session.Status == SessionStatus.Active)
            {
                Result revokeResult = session.Revoke(BackChannelLogoutReason, timeProvider);
                if (revokeResult.IsSuccess)
                {
                    revokedCount++;
                }
            }
            else if (session is null)
            {
                revokedCount = 1;
            }
        }
        else if (sub is not null)
        {
            DateTimeOffset now = timeProvider.GetUtcNow();
            await notBeforeStore
                .SetNotBeforeAsync(sub, now, cfg.NotBeforeTtl, cancellationToken)
                .ConfigureAwait(false);

            UserProfile? profile = await userProfileRepository
                .GetByKeycloakSubjectIdAsync(sub, cancellationToken)
                .ConfigureAwait(false);

            if (profile is not null)
            {
                IReadOnlyList<UserSession> activeSessions = await userSessionRepository
                    .GetActiveByUserIdAsync(profile.Id, cancellationToken)
                    .ConfigureAwait(false);

                List<string> sids = new(activeSessions.Count);
                foreach (UserSession session in activeSessions)
                {
                    if (session.Revoke(BackChannelLogoutReason, timeProvider).IsSuccess)
                    {
                        sids.Add(session.KeycloakSessionId);
                        revokedCount++;
                    }
                }

                if (sids.Count > 0)
                {
                    await sessionRevocationStore
                        .RevokeSessionsAsync(sids, cfg.SidRevocationTtl, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            else
            {
                revokedCount = 1;
            }
        }

        IdentityTelemetry.Revocations.Add(
            Math.Max(1, revokedCount),
            new KeyValuePair<string, object?>("source", "backchannel_logout"),
            new KeyValuePair<string, object?>("outcome", "revoked"));
        IdentityLog.BackChannelLogoutProcessed(logger, sid is not null, sub is not null, revokedCount);

        return Result.Success();
    }
}
