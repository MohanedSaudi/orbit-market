using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Domain.Roles;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.Roles.RevokeRole;

internal sealed class RevokeRoleCommandHandler(
    IUserProfileRepository userProfileRepository,
    IRoleAssignmentRepository roleAssignmentRepository,
    IKeycloakRoleSynchronizer keycloakRoleSynchronizer,
    TimeProvider timeProvider,
    ILogger<RevokeRoleCommandHandler> logger) : ICommandHandler<RevokeRoleCommand>
{
    public async Task<Result> HandleAsync(RevokeRoleCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.revoke_role");
        activity?.SetTag("orbit.identity.user_id", request.UserId);
        activity?.SetTag("orbit.identity.role", request.RoleName);

        Result<RoleName> roleResult = RoleName.Create(request.RoleName);
        if (roleResult.IsFailure)
        {
            return roleResult.Error;
        }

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
            return RoleAssignmentErrors.RoleNotAssigned;
        }

        RoleName role = roleResult.Value;
        Result revokeResult = assignment.Revoke(role, request.Reason, timeProvider);
        if (revokeResult.IsFailure)
        {
            return revokeResult;
        }

        Result syncResult = await keycloakRoleSynchronizer
            .RevokeRoleAsync(profile.KeycloakSubjectId, role.Value, cancellationToken)
            .ConfigureAwait(false);

        if (syncResult.IsFailure)
        {
            IdentityTelemetry.RoleChanges.Add(
                1,
                new KeyValuePair<string, object?>("action", "revoke"),
                new KeyValuePair<string, object?>("outcome", "keycloak_failed"));
            IdentityLog.KeycloakSyncFailed(logger, request.UserId, "revoke_role", syncResult.Error.Code);
            return syncResult;
        }

        IdentityTelemetry.RoleChanges.Add(
            1,
            new KeyValuePair<string, object?>("action", "revoke"),
            new KeyValuePair<string, object?>("outcome", "revoked"));

        return Result.Success();
    }
}
