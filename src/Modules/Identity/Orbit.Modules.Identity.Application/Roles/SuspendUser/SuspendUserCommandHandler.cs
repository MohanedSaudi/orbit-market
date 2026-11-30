using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Domain.Roles;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.Roles.SuspendUser;

internal sealed class SuspendUserCommandHandler(
    IUserProfileRepository userProfileRepository,
    IRoleAssignmentRepository roleAssignmentRepository,
    IKeycloakRoleSynchronizer keycloakRoleSynchronizer,
    INotBeforeStore notBeforeStore,
    TimeProvider timeProvider,
    ILogger<SuspendUserCommandHandler> logger) : ICommandHandler<SuspendUserCommand>
{
    private static readonly TimeSpan DefaultNotBeforeTtl = TimeSpan.FromHours(12);

    public async Task<Result> HandleAsync(SuspendUserCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.suspend_user");
        activity?.SetTag("orbit.identity.user_id", request.UserId);

        UserId userId = UserId.From(request.UserId);
        UserProfile? profile = await userProfileRepository
            .GetByIdAsync(userId, cancellationToken)
            .ConfigureAwait(false);
        if (profile is null)
        {
            return RoleApplicationErrors.UserNotFound;
        }

        RoleAssignment? assignment = await roleAssignmentRepository
            .GetByUserIdAsync(userId, cancellationToken)
            .ConfigureAwait(false);
        if (assignment is null)
        {
            assignment = RoleAssignment.Create(userId, timeProvider);
            await roleAssignmentRepository.AddAsync(assignment, cancellationToken).ConfigureAwait(false);
        }

        Result suspendResult = assignment.Suspend(request.Reason, timeProvider);
        if (suspendResult.IsFailure)
        {
            return suspendResult;
        }

        Result disableResult = await keycloakRoleSynchronizer
            .DisableUserAsync(profile.KeycloakSubjectId, cancellationToken)
            .ConfigureAwait(false);
        if (disableResult.IsFailure)
        {
            IdentityTelemetry.UserSuspensions.Add(
                1,
                new KeyValuePair<string, object?>("action", "suspend"),
                new KeyValuePair<string, object?>("outcome", "keycloak_failed"));
            IdentityLog.KeycloakSyncFailed(logger, request.UserId, "disable_user", disableResult.Error.Code);
            return disableResult;
        }

        await notBeforeStore
            .SetNotBeforeAsync(profile.KeycloakSubjectId, timeProvider.GetUtcNow(), DefaultNotBeforeTtl, cancellationToken)
            .ConfigureAwait(false);

        IdentityTelemetry.UserSuspensions.Add(
            1,
            new KeyValuePair<string, object?>("action", "suspend"),
            new KeyValuePair<string, object?>("outcome", "suspended"));
        IdentityLog.UserSuspended(logger, request.UserId, request.Reason.Trim());

        return Result.Success();
    }
}
