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
/// Grants the <see cref="RoleName.VendorOwner"/> role when a vendor application is approved.
/// Runs inside the consumer host's single PostgreSQL transaction (after transactional inbox deduplication)
/// and is also aggregate-level idempotent.
/// </summary>
internal sealed class OnVendorApprovedHandler(
    IUserProfileRepository userProfileRepository,
    IRoleAssignmentRepository roleAssignmentRepository,
    IKeycloakRoleSynchronizer keycloakRoleSynchronizer,
    TimeProvider timeProvider,
    ILogger<OnVendorApprovedHandler> logger) : IIntegrationEventHandler<VendorApprovedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<VendorApprovedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.on_vendor_approved");
        activity?.SetTag("orbit.identity.event_id", context.EventId);
        activity?.SetTag("orbit.identity.user_id", context.Message.OwnerUserId);
        activity?.SetTag("orbit.vendors.store_id", context.Message.StoreId);

        if (context.Message.OwnerUserId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("VendorApproved event contained an empty OwnerUserId.");
        }

        UserId userId = UserId.From(context.Message.OwnerUserId);
        UserProfile? profile = await userProfileRepository
            .GetByIdAsync(userId, cancellationToken)
            .ConfigureAwait(false);
        if (profile is null)
        {
            throw new InvalidOperationException(
                $"User profile '{context.Message.OwnerUserId}' was not found while handling VendorApproved event '{context.EventId}'.");
        }

        RoleAssignment? assignment = await roleAssignmentRepository
            .GetByUserIdAsync(userId, cancellationToken)
            .ConfigureAwait(false);
        if (assignment is null)
        {
            assignment = RoleAssignment.Create(userId, timeProvider);
            await roleAssignmentRepository.AddAsync(assignment, cancellationToken).ConfigureAwait(false);
        }

        if (assignment.Roles.Contains(RoleName.VendorOwner))
        {
            IdentityTelemetry.ConsumerEvents.Add(
                1,
                new KeyValuePair<string, object?>("event_type", VendorEventTypes.VendorApproved),
                new KeyValuePair<string, object?>("outcome", "already_granted"));
            IdentityLog.ConsumerEventProcessed(logger, context.EventId, VendorEventTypes.VendorApproved, userId.Value, "already_granted");
            return;
        }

        Result grantResult = assignment.Grant(RoleName.VendorOwner, timeProvider);
        if (grantResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"Cannot grant VendorOwner to user '{userId.Value}': {grantResult.Error.Code} ({grantResult.Error.Description}).");
        }

        assignment.ClearDomainEvents();

        Result syncResult = await keycloakRoleSynchronizer
            .GrantRoleAsync(profile.KeycloakSubjectId, RoleName.VendorOwner.Value, cancellationToken)
            .ConfigureAwait(false);
        if (syncResult.IsFailure)
        {
            IdentityLog.KeycloakSyncFailed(logger, userId.Value, "on_vendor_approved", syncResult.Error.Code);
            throw new InvalidOperationException(
                $"Failed to synchronize VendorOwner role in Keycloak for user '{userId.Value}': {syncResult.Error.Code}.");
        }

        IdentityTelemetry.ConsumerEvents.Add(
            1,
            new KeyValuePair<string, object?>("event_type", VendorEventTypes.VendorApproved),
            new KeyValuePair<string, object?>("outcome", "granted"));
        IdentityLog.ConsumerEventProcessed(logger, context.EventId, VendorEventTypes.VendorApproved, userId.Value, "granted");
    }
}
