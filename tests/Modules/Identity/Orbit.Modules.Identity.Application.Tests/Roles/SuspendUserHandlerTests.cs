using System.Net;
using System.Net.Http.Json;

using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Roles.ReinstateUser;
using Orbit.Modules.Identity.Application.Roles.SuspendUser;
using Orbit.Modules.Identity.Application.Tests.TestDoubles;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.Roles;
using Orbit.Modules.Identity.Domain.UserProfiles;
using Orbit.Modules.Identity.Presentation.Roles;

namespace Orbit.Modules.Identity.Application.Tests.Roles;

public sealed class SuspendUserHandlerTests
{
    [Fact]
    public async Task SuspendUser_ValidRequest_WritesNotBeforeInRedis_DisablesInKeycloak_AndEmitsUserSuspendedOutbox()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 14, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(now, cancellationToken: ct);
        UserProfile profile = SeedProfile(host, "kc-sub-suspend-1", "suspend1@orbit.market");

        using IServiceScope scope = host.Services.CreateScope();
        IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        Result result = await dispatcher.SendAsync(new SuspendUserCommand(profile.Id.Value, "Fraud investigation"), ct);

        Assert.True(result.IsSuccess);

        RoleAssignment? assignment = await host.RoleAssignments.GetByUserIdAsync(profile.Id, ct);
        Assert.NotNull(assignment);
        Assert.True(assignment.IsSuspended);
        Assert.Equal("Fraud investigation", assignment.SuspensionReason);
        Assert.Equal(now, assignment.SuspendedAt);

        DateTimeOffset? notBefore = await host.NotBeforeStore.GetNotBeforeAsync("kc-sub-suspend-1", ct);
        Assert.Equal(now, notBefore);

        Assert.Contains("kc-sub-suspend-1", host.KeycloakRoleSynchronizer.DisabledSubjects);

        CapturedOutboxEvent outboxEvent = Assert.Single(host.Outbox.Events);
        Assert.Equal("identity.user-suspended", outboxEvent.EventType);
        Assert.Equal(1, outboxEvent.Version);
        UserSuspendedIntegrationEvent payload = Assert.IsType<UserSuspendedIntegrationEvent>(outboxEvent.Payload);
        Assert.Equal(profile.Id.Value, payload.UserId);
        Assert.Equal("Fraud investigation", payload.Reason);
        Assert.Equal(now, payload.OccurredAt);
    }

    [Fact]
    public async Task SuspendUser_WhenKeycloakDisableFails_DoesNotWriteNotBeforeOrEmitOutbox()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);
        UserProfile profile = SeedProfile(host, "kc-sub-suspend-fail", "suspendfail@orbit.market");
        host.KeycloakRoleSynchronizer.NextFailure = Error.Failure("Identity.Keycloak.RoleSyncFailed", "Keycloak unavailable");

        using IServiceScope scope = host.Services.CreateScope();
        IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        Result result = await dispatcher.SendAsync(new SuspendUserCommand(profile.Id.Value, "Policy violation"), ct);

        Assert.True(result.IsFailure);
        Assert.Equal("Identity.Keycloak.RoleSyncFailed", result.Error.Code);
        Assert.Null(await host.NotBeforeStore.GetNotBeforeAsync("kc-sub-suspend-fail", ct));
        Assert.Empty(host.Outbox.Events);
    }

    [Fact]
    public async Task SuspendUser_AlreadySuspended_ReturnsConflict_WithoutDuplicateSideEffects()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);
        UserProfile profile = SeedProfile(host, "kc-sub-suspend-dup", "suspenddup@orbit.market");

        using (IServiceScope scope1 = host.Services.CreateScope())
        {
            Result first = await scope1.ServiceProvider.GetRequiredService<IDispatcher>()
                .SendAsync(new SuspendUserCommand(profile.Id.Value, "First reason"), ct);
            Assert.True(first.IsSuccess);
        }

        using (IServiceScope scope2 = host.Services.CreateScope())
        {
            Result second = await scope2.ServiceProvider.GetRequiredService<IDispatcher>()
                .SendAsync(new SuspendUserCommand(profile.Id.Value, "Second reason"), ct);
            Assert.True(second.IsFailure);
            Assert.Equal(RoleAssignmentErrors.AlreadySuspended.Code, second.Error.Code);
        }

        Assert.Single(host.KeycloakRoleSynchronizer.DisabledSubjects);
        Assert.Single(host.Outbox.Events);
    }

    [Fact]
    public async Task ReinstateUser_SuspendedUser_ClearsSuspension_EnablesInKeycloak_AndKeepsNotBefore()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset suspendedAt = new(2026, 11, 30, 14, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(suspendedAt, cancellationToken: ct);
        UserProfile profile = SeedProfile(host, "kc-sub-reinstate-1", "reinstate@orbit.market");

        using (IServiceScope scope1 = host.Services.CreateScope())
        {
            Result suspended = await scope1.ServiceProvider.GetRequiredService<IDispatcher>()
                .SendAsync(new SuspendUserCommand(profile.Id.Value, "Temporary hold"), ct);
            Assert.True(suspended.IsSuccess);
        }

        host.TimeProvider.Advance(TimeSpan.FromHours(1));

        using (IServiceScope scope2 = host.Services.CreateScope())
        {
            Result reinstated = await scope2.ServiceProvider.GetRequiredService<IDispatcher>()
                .SendAsync(new ReinstateUserCommand(profile.Id.Value), ct);
            Assert.True(reinstated.IsSuccess);
        }

        RoleAssignment? assignment = await host.RoleAssignments.GetByUserIdAsync(profile.Id, ct);
        Assert.NotNull(assignment);
        Assert.False(assignment.IsSuspended);
        Assert.Null(assignment.SuspendedAt);
        Assert.Contains("kc-sub-reinstate-1", host.KeycloakRoleSynchronizer.EnabledSubjects);
        Assert.Equal(suspendedAt, await host.NotBeforeStore.GetNotBeforeAsync("kc-sub-reinstate-1", ct));
    }

    [Fact]
    public async Task SuspendAndReinstateEndpoints_EnforceAdminPolicy_AndValidateReason()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);
        UserProfile profile = SeedProfile(host, "kc-sub-ep-1", "ep1@orbit.market");
        string suspendUrl = $"/api/v1/identity/users/{profile.Id.Value:D}/suspend";
        string reinstateUrl = $"/api/v1/identity/users/{profile.Id.Value:D}/reinstate";

        // Unauthenticated -> 401
        using HttpResponseMessage unauth = await host.Client.PostAsJsonAsync(suspendUrl, new SuspendUserRequest("Abuse"), ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        // Authenticated non-admin -> 403
        using HttpRequestMessage buyerReq = new(HttpMethod.Post, suspendUrl)
        {
            Content = JsonContent.Create(new SuspendUserRequest("Abuse"))
        };
        buyerReq.Headers.Add(TestHeaderAuthHandler.SubjectHeader, "kc-buyer-1");
        buyerReq.Headers.Add(TestHeaderAuthHandler.RolesHeader, "Buyer");
        using HttpResponseMessage forbidden = await host.Client.SendAsync(buyerReq, ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        // Admin with blank reason -> 400
        using HttpRequestMessage badReq = new(HttpMethod.Post, suspendUrl)
        {
            Content = JsonContent.Create(new SuspendUserRequest("   "))
        };
        badReq.Headers.Add(TestHeaderAuthHandler.SubjectHeader, "kc-admin-1");
        badReq.Headers.Add(TestHeaderAuthHandler.RolesHeader, "Admin");
        using HttpResponseMessage badResp = await host.Client.SendAsync(badReq, ct);
        Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);

        // Admin valid suspend -> 204
        using HttpRequestMessage adminSuspendReq = new(HttpMethod.Post, suspendUrl)
        {
            Content = JsonContent.Create(new SuspendUserRequest("Chargeback fraud"))
        };
        adminSuspendReq.Headers.Add(TestHeaderAuthHandler.SubjectHeader, "kc-admin-1");
        adminSuspendReq.Headers.Add(TestHeaderAuthHandler.RolesHeader, "Admin");
        using HttpResponseMessage suspendResp = await host.Client.SendAsync(adminSuspendReq, ct);
        Assert.Equal(HttpStatusCode.NoContent, suspendResp.StatusCode);

        // Admin valid reinstate -> 204
        using HttpRequestMessage adminReinstateReq = new(HttpMethod.Post, reinstateUrl);
        adminReinstateReq.Headers.Add(TestHeaderAuthHandler.SubjectHeader, "kc-admin-1");
        adminReinstateReq.Headers.Add(TestHeaderAuthHandler.RolesHeader, "Admin");
        using HttpResponseMessage reinstateResp = await host.Client.SendAsync(adminReinstateReq, ct);
        Assert.Equal(HttpStatusCode.NoContent, reinstateResp.StatusCode);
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
