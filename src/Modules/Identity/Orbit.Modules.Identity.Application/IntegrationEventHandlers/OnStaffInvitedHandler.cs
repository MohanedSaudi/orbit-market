using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Domain.Roles;
using Orbit.Modules.Identity.Domain.UserProfiles;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Identity.Application.IntegrationEventHandlers;

/// <summary>
/// Prepares the <see cref="RoleName.VendorStaff"/> role binding when a vendor owner invites a staff member.
/// Grants the role idempotently if the invited user already holds a profile, or defers cleanly if unregistered.
/// </summary>
internal sealed class OnStaffInvitedHandler(
    IUserProfileRepository userProfileRepository,
    IRoleAssignmentRepository roleAssignmentRepository,
    IKeycloakRoleSynchronizer keycloakRoleSynchronizer,
    TimeProvider timeProvider,
    ILogger<OnStaffInvitedHandler> logger) : IIntegrationEventHandler<StaffInvitedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<StaffInvitedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.on_staff_invited");
        activity?.SetTag("orbit.identity.event_id", context.EventId);
        activity?.SetTag("orbit.vendors.store_id", context.Message.StoreId);

        string requestedRole = string.IsNullOrWhiteSpace(context.Message.RoleName)
            ? RoleName.VendorStaff.Value
            : context.Message.RoleName;

        Result<RoleName> roleResult = RoleName.Create(requestedRole);
        if (roleResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"StaffInvited event '{context.EventId}' requested unsupported role '{requestedRole}'.");
        }

        UserProfile? profile = await ResolveProfileAsync(context.Message, cancellationToken).ConfigureAwait(false);
        if (profile is null)
        {
            IdentityTelemetry.ConsumerEvents.Add(
                1,
                new KeyValuePair<string, object?>("event_type", VendorEventTypes.StaffInvited),
                new KeyValuePair<string, object?>("outcome", "deferred_unregistered"));
            IdentityLog.StaffInvitationDeferred(logger, context.EventId, context.Message.StoreId);
            return;
        }

        RoleAssignment? assignment = await roleAssignmentRepository
            .GetByUserIdAsync(profile.Id, cancellationToken)
            .ConfigureAwait(false);
        if (assignment is null)
        {
            assignment = RoleAssignment.Create(profile.Id, timeProvider);
            await roleAssignmentRepository.AddAsync(assignment, cancellationToken).ConfigureAwait(false);
        }

        RoleName role = roleResult.Value;
        if (assignment.Roles.Contains(role))
        {
            IdentityTelemetry.ConsumerEvents.Add(
                1,
                new KeyValuePair<string, object?>("event_type", VendorEventTypes.StaffInvited),
                new KeyValuePair<string, object?>("outcome", "already_granted"));
            IdentityLog.ConsumerEventProcessed(logger, context.EventId, VendorEventTypes.StaffInvited, profile.Id.Value, "already_granted");
            return;
        }

        Result grantResult = assignment.Grant(role, timeProvider);
        if (grantResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"Cannot grant '{role.Value}' to invited user '{profile.Id.Value}': {grantResult.Error.Code}.");
        }

        assignment.ClearDomainEvents();

        Result syncResult = await keycloakRoleSynchronizer
            .GrantRoleAsync(profile.KeycloakSubjectId, role.Value, cancellationToken)
            .ConfigureAwait(false);
        if (syncResult.IsFailure)
        {
            IdentityLog.KeycloakSyncFailed(logger, profile.Id.Value, "on_staff_invited", syncResult.Error.Code);
            throw new InvalidOperationException(
                $"Failed to synchronize '{role.Value}' role in Keycloak for user '{profile.Id.Value}': {syncResult.Error.Code}.");
        }

        IdentityTelemetry.ConsumerEvents.Add(
            1,
            new KeyValuePair<string, object?>("event_type", VendorEventTypes.StaffInvited),
            new KeyValuePair<string, object?>("outcome", "granted"));
        IdentityLog.ConsumerEventProcessed(logger, context.EventId, VendorEventTypes.StaffInvited, profile.Id.Value, "granted");
    }

    private async Task<UserProfile?> ResolveProfileAsync(
        StaffInvitedIntegrationEvent message,
        CancellationToken cancellationToken)
    {
        if (message.InvitedUserId.HasValue && message.InvitedUserId.Value != Guid.Empty)
        {
            UserProfile? byId = await userProfileRepository
                .GetByIdAsync(UserId.From(message.InvitedUserId.Value), cancellationToken)
                .ConfigureAwait(false);
            if (byId is not null)
            {
                return byId;
            }
        }

        if (!string.IsNullOrWhiteSpace(message.Email))
        {
            Result<Email> emailResult = Email.Create(message.Email);
            if (emailResult.IsSuccess)
            {
                return await userProfileRepository
                    .GetByEmailAsync(emailResult.Value, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        return null;
    }
}
