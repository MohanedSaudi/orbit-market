using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Domain.Roles;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.Roles.GrantRole;

internal sealed class GrantRoleCommandHandler(
    IUserProfileRepository userProfileRepository,
    IRoleAssignmentRepository roleAssignmentRepository,
    IKeycloakRoleSynchronizer keycloakRoleSynchronizer,
    TimeProvider timeProvider,
    ILogger<GrantRoleCommandHandler> logger) : ICommandHandler<GrantRoleCommand>
{
    public async Task<Result> HandleAsync(GrantRoleCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.grant_role");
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
            assignment = RoleAssignment.Create(userId, timeProvider);
            await roleAssignmentRepository.AddAsync(assignment, cancellationToken).ConfigureAwait(false);
        }

        if (assignment.IsSuspended)
        {
            return RoleAssignmentErrors.UserSuspended;
        }

        RoleName role = roleResult.Value;
        bool alreadyHeld = assignment.Roles.Contains(role);
        if (!alreadyHeld)
        {
            Result grantResult = assignment.Grant(role, timeProvider);
            if (grantResult.IsFailure)
            {
                return grantResult;
            }
        }

        Result syncResult = await keycloakRoleSynchronizer
            .GrantRoleAsync(profile.KeycloakSubjectId, role.Value, cancellationToken)
            .ConfigureAwait(false);

        if (syncResult.IsFailure)
        {
            IdentityTelemetry.RoleChanges.Add(
                1,
                new KeyValuePair<string, object?>("action", "grant"),
                new KeyValuePair<string, object?>("outcome", "keycloak_failed"));
            IdentityLog.KeycloakSyncFailed(logger, request.UserId, "grant_role", syncResult.Error.Code);
            return syncResult;
        }

        IdentityTelemetry.RoleChanges.Add(
            1,
            new KeyValuePair<string, object?>("action", "grant"),
            new KeyValuePair<string, object?>("outcome", alreadyHeld ? "idempotent_sync" : "granted"));

        return Result.Success();
    }
}
