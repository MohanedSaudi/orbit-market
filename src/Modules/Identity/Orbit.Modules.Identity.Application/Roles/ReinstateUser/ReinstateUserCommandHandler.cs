using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Domain.Roles;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.Roles.ReinstateUser;

internal sealed class ReinstateUserCommandHandler(
    IUserProfileRepository userProfileRepository,
    IRoleAssignmentRepository roleAssignmentRepository,
    IKeycloakRoleSynchronizer keycloakRoleSynchronizer,
    TimeProvider timeProvider,
    ILogger<ReinstateUserCommandHandler> logger) : ICommandHandler<ReinstateUserCommand>
{
    public async Task<Result> HandleAsync(ReinstateUserCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.reinstate_user");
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
            return RoleAssignmentErrors.NotSuspended;
        }

        Result reinstateResult = assignment.Reinstate(timeProvider);
        if (reinstateResult.IsFailure)
        {
            return reinstateResult;
        }

        Result enableResult = await keycloakRoleSynchronizer
            .EnableUserAsync(profile.KeycloakSubjectId, cancellationToken)
            .ConfigureAwait(false);
        if (enableResult.IsFailure)
        {
            IdentityTelemetry.UserSuspensions.Add(
                1,
                new KeyValuePair<string, object?>("action", "reinstate"),
                new KeyValuePair<string, object?>("outcome", "keycloak_failed"));
            IdentityLog.KeycloakSyncFailed(logger, request.UserId, "enable_user", enableResult.Error.Code);
            return enableResult;
        }

        IdentityTelemetry.UserSuspensions.Add(
            1,
            new KeyValuePair<string, object?>("action", "reinstate"),
            new KeyValuePair<string, object?>("outcome", "reinstated"));
        IdentityLog.UserReinstated(logger, request.UserId);

        return Result.Success();
    }
}
