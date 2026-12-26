using System.Net;
using System.Net.Http.Json;

using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.IntegrationEventHandlers;
using Orbit.Modules.Identity.Application.Roles.GetUserRoles;
using Orbit.Modules.Identity.Application.Roles.GrantRole;
using Orbit.Modules.Identity.Application.Roles.RevokeRole;
using Orbit.Modules.Identity.Application.Tests.TestDoubles;
using Orbit.Modules.Identity.Domain.Roles;
using Orbit.Modules.Identity.Domain.UserProfiles;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Identity.Application.Tests.Roles;

public sealed class GrantAndRevokeRoleTests
{
    [Fact]
    public async Task GrantRole_UpdatesDb_AndInvokesKeycloakSynchronizer_Idempotently()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);
        UserProfile profile = SeedProfile(host, "kc-sub-role-1", "role1@orbit.market");

        using (IServiceScope scope1 = host.Services.CreateScope())
        {
            Result first = await scope1.ServiceProvider.GetRequiredService<IDispatcher>()
                .SendAsync(new GrantRoleCommand(profile.Id.Value, RoleName.VendorOwner.Value), ct);
            Assert.True(first.IsSuccess);
        }

        // Second grant of same role is idempotent in DB and synchronizes cleanly without error.
        using (IServiceScope scope2 = host.Services.CreateScope())
        {
            Result second = await scope2.ServiceProvider.GetRequiredService<IDispatcher>()
                .SendAsync(new GrantRoleCommand(profile.Id.Value, RoleName.VendorOwner.Value), ct);
            Assert.True(second.IsSuccess);
        }

        RoleAssignment? assignment = await host.RoleAssignments.GetByUserIdAsync(profile.Id, ct);
        Assert.NotNull(assignment);
        Assert.Single(assignment.Roles);
        Assert.Contains(RoleName.VendorOwner, assignment.Roles);
        Assert.Equal(2, host.KeycloakRoleSynchronizer.GrantedRoles.Count(x =>
            x.SubjectId == "kc-sub-role-1" && x.RoleName == RoleName.VendorOwner.Value));
    }

    [Fact]
    public async Task RevokeRole_RemovesRoleFromDb_AndSynchronizesWithKeycloak()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);
        UserProfile profile = SeedProfile(host, "kc-sub-role-2", "role2@orbit.market");

        using (IServiceScope scope1 = host.Services.CreateScope())
        {
            Result grant = await scope1.ServiceProvider.GetRequiredService<IDispatcher>()
                .SendAsync(new GrantRoleCommand(profile.Id.Value, RoleName.VendorStaff.Value), ct);
            Assert.True(grant.IsSuccess);
        }

        using (IServiceScope scope2 = host.Services.CreateScope())
        {
            Result revoke = await scope2.ServiceProvider.GetRequiredService<IDispatcher>()
                .SendAsync(new RevokeRoleCommand(profile.Id.Value, RoleName.VendorStaff.Value, "Left store team"), ct);
            Assert.True(revoke.IsSuccess);
        }

        RoleAssignment? assignment = await host.RoleAssignments.GetByUserIdAsync(profile.Id, ct);
        Assert.NotNull(assignment);
        Assert.Empty(assignment.Roles);
        Assert.Contains(("kc-sub-role-2", RoleName.VendorStaff.Value), host.KeycloakRoleSynchronizer.RevokedRoles);
    }

    [Fact]
    public async Task GetUserRolesEndpoint_AdminOnly_ReturnsRolesForUser()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);
        UserProfile profile = SeedProfile(host, "kc-sub-role-3", "role3@orbit.market");

        using (IServiceScope scope = host.Services.CreateScope())
        {
            Result grant = await scope.ServiceProvider.GetRequiredService<IDispatcher>()
                .SendAsync(new GrantRoleCommand(profile.Id.Value, RoleName.VendorOwner.Value), ct);
            Assert.True(grant.IsSuccess);
        }

        string url = $"/api/v1/identity/users/{profile.Id.Value:D}/roles";

        using HttpRequestMessage buyerReq = new(HttpMethod.Get, url);
        buyerReq.Headers.Add(TestHeaderAuthHandler.SubjectHeader, "kc-buyer-1");
        buyerReq.Headers.Add(TestHeaderAuthHandler.RolesHeader, "Buyer");
        using HttpResponseMessage forbidden = await host.Client.SendAsync(buyerReq, ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using HttpRequestMessage adminReq = new(HttpMethod.Get, url);
        adminReq.Headers.Add(TestHeaderAuthHandler.SubjectHeader, "kc-admin-1");
        adminReq.Headers.Add(TestHeaderAuthHandler.RolesHeader, "Admin");
        using HttpResponseMessage okResp = await host.Client.SendAsync(adminReq, ct);
        Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);

        GetUserRolesResponse? body = await okResp.Content.ReadFromJsonAsync<GetUserRolesResponse>(ct);
        Assert.NotNull(body);
        Assert.Equal(profile.Id.Value, body.UserId);
        Assert.Contains(RoleName.VendorOwner.Value, body.Roles);
        Assert.False(body.IsSuspended);
    }

    [Fact]
    public async Task OnVendorApprovedHandler_DeliveredTwice_GrantsVendorOwnerOnce_AndSyncsKeycloakWithoutError()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 15, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(now, cancellationToken: ct);
        UserProfile owner = SeedProfile(host, "kc-sub-vendor-owner", "owner@orbit.market");

        Guid eventId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid applicationId = Guid.CreateVersion7();
        VendorApprovedIntegrationEvent message = new(eventId, now, storeId, owner.Id.Value, applicationId, "Test Store");
        ConsumeContext<VendorApprovedIntegrationEvent> context = new(
            Message: message,
            EventId: eventId,
            EventType: VendorEventTypes.VendorApproved,
            Version: 1,
            OccurredAt: now,
            AggregateId: storeId.ToString("D"),
            AggregateVersion: 1,
            CorrelationId: "corr-1",
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);

        using (IServiceScope scope1 = host.Services.CreateScope())
        {
            IIntegrationEventHandler<VendorApprovedIntegrationEvent> handler =
                scope1.ServiceProvider.GetRequiredService<IIntegrationEventHandler<VendorApprovedIntegrationEvent>>();
            await handler.HandleAsync(context, ct);
        }

        // Duplicate delivery of the same event must be idempotent without error.
        using (IServiceScope scope2 = host.Services.CreateScope())
        {
            IIntegrationEventHandler<VendorApprovedIntegrationEvent> handler =
                scope2.ServiceProvider.GetRequiredService<IIntegrationEventHandler<VendorApprovedIntegrationEvent>>();
            await handler.HandleAsync(context, ct);
        }

        RoleAssignment? assignment = await host.RoleAssignments.GetByUserIdAsync(owner.Id, ct);
        Assert.NotNull(assignment);
        Assert.Single(assignment.Roles);
        Assert.Contains(RoleName.VendorOwner, assignment.Roles);
        Assert.Single(host.KeycloakRoleSynchronizer.GrantedRoles);
        Assert.Equal(("kc-sub-vendor-owner", RoleName.VendorOwner.Value), host.KeycloakRoleSynchronizer.GrantedRoles[0]);
    }

    [Fact]
    public async Task OnStaffInvitedHandler_ExistingUserGrantsVendorStaff_AndUnregisteredUserNoOpsCleanly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 15, 30, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(now, cancellationToken: ct);
        UserProfile staff = SeedProfile(host, "kc-sub-staff-1", "staff@orbit.market");
        Guid storeId = Guid.CreateVersion7();

        using (IServiceScope scope = host.Services.CreateScope())
        {
            IIntegrationEventHandler<StaffInvitedIntegrationEvent> handler =
                scope.ServiceProvider.GetRequiredService<IIntegrationEventHandler<StaffInvitedIntegrationEvent>>();

            Guid registeredEventId = Guid.CreateVersion7();
            await handler.HandleAsync(
                new ConsumeContext<StaffInvitedIntegrationEvent>(
                    new StaffInvitedIntegrationEvent(registeredEventId, now, storeId, staff.Id.Value, "staff@orbit.market", RoleName.VendorStaff.Value),
                    registeredEventId,
                    VendorEventTypes.StaffInvited,
                    1,
                    now,
                    storeId.ToString("D"),
                    1,
                    null,
                    null,
                    null,
                    1,
                    0),
                ct);

            Guid unregisteredEventId = Guid.CreateVersion7();
            await handler.HandleAsync(
                new ConsumeContext<StaffInvitedIntegrationEvent>(
                    new StaffInvitedIntegrationEvent(unregisteredEventId, now, storeId, null, "not-registered-yet@orbit.market", RoleName.VendorStaff.Value),
                    unregisteredEventId,
                    VendorEventTypes.StaffInvited,
                    1,
                    now,
                    storeId.ToString("D"),
                    2,
                    null,
                    null,
                    null,
                    1,
                    0),
                ct);
        }

        RoleAssignment? assignment = await host.RoleAssignments.GetByUserIdAsync(staff.Id, ct);
        Assert.NotNull(assignment);
        Assert.Contains(RoleName.VendorStaff, assignment.Roles);
        Assert.Single(host.KeycloakRoleSynchronizer.GrantedRoles);
        Assert.Equal(("kc-sub-staff-1", RoleName.VendorStaff.Value), host.KeycloakRoleSynchronizer.GrantedRoles[0]);
    }

    private static UserProfile SeedProfile(IdentityEndpointTestHost host, string subjectId, string emailAddress)
    {
        Email email = Email.Create(emailAddress).Value;
        UserProfile profile = UserProfile.Register(subjectId, email, "Test User", null, host.TimeProvider).Value;
        profile.ClearDomainEvents();
        host.Profiles.AddAsync(profile, CancellationToken.None).GetAwaiter().GetResult();
        return profile;
    }
}
