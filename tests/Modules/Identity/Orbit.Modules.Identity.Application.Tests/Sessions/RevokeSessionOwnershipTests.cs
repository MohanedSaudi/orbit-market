using System.Net;
using System.Net.Http.Json;

using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Sessions.ListMySessions;
using Orbit.Modules.Identity.Application.Sessions.RevokeAllSessions;
using Orbit.Modules.Identity.Application.Sessions.RevokeSession;
using Orbit.Modules.Identity.Application.Tests.TestDoubles;
using Orbit.Modules.Identity.Contracts.Dtos;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.Sessions;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.Tests.Sessions;

public sealed class RevokeSessionOwnershipTests
{
    [Fact]
    public async Task RevokeOneOfTwoSessions_WritesSidToRedisSynchronously_RevokesKeycloak_AndEmitsOutbox()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(now, cancellationToken: ct);

        UserProfile userA = SeedProfile(host, "kc-sub-a", "usera@orbit.market");
        UserSession sessionA1 = SeedSession(host, userA.Id, "kc-sid-a1", "Chrome", "10.0.0.1");
        UserSession sessionA2 = SeedSession(host, userA.Id, "kc-sid-a2", "iPhone", "10.0.0.2");

        using HttpRequestMessage request = new(HttpMethod.Delete, $"/api/v1/identity/sessions/{sessionA1.Id.Value:D}");
        request.Headers.Add(TestHeaderAuthHandler.SubjectHeader, "kc-sub-a");

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        // Session A1 is revoked in DB, Redis, Keycloak, and outbox; Session A2 stays active.
        Assert.Equal(SessionStatus.Revoked, sessionA1.Status);
        Assert.Equal(SessionStatus.Active, sessionA2.Status);
        Assert.True(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-a1", ct));
        Assert.False(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-a2", ct));
        Assert.Equal(["kc-sid-a1"], host.KeycloakSessionClient.RevokedSessionIds);

        CapturedOutboxEvent outboxEvent = Assert.Single(host.Outbox.Events);
        Assert.Equal("identity.session-revoked", outboxEvent.EventType);
        SessionRevokedIntegrationEvent payload = Assert.IsType<SessionRevokedIntegrationEvent>(outboxEvent.Payload);
        Assert.Equal(sessionA1.Id.Value, payload.SessionId);
        Assert.Equal(userA.Id.Value, payload.UserId);
        Assert.Equal("kc-sid-a1", payload.KeycloakSessionId);
    }

    [Fact]
    public async Task RevokeSession_CrossUserIdorAttempt_Returns403_AndLeavesTargetSessionUntouched()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(now, cancellationToken: ct);

        UserProfile userA = SeedProfile(host, "kc-sub-victim", "victim@orbit.market");
        _ = SeedProfile(host, "kc-sub-attacker", "attacker@orbit.market");
        UserSession victimSession = SeedSession(host, userA.Id, "kc-sid-victim", "Safari", "10.0.0.9");

        using HttpRequestMessage idorRequest = new(HttpMethod.Delete, $"/api/v1/identity/sessions/{victimSession.Id.Value:D}");
        idorRequest.Headers.Add(TestHeaderAuthHandler.SubjectHeader, "kc-sub-attacker");

        using HttpResponseMessage response = await host.Client.SendAsync(idorRequest, ct);
        Assert.True(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound);

        Assert.Equal(SessionStatus.Active, victimSession.Status);
        Assert.False(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-victim", ct));
        Assert.Empty(host.KeycloakSessionClient.RevokedSessionIds);
        Assert.Empty(host.Outbox.Events);
    }

    [Fact]
    public async Task ListMySessions_ReturnsOnlyCallersActiveSessions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(now, cancellationToken: ct);

        UserProfile userA = SeedProfile(host, "kc-sub-list-a", "lista@orbit.market");
        UserProfile userB = SeedProfile(host, "kc-sub-list-b", "listb@orbit.market");

        UserSession activeA = SeedSession(host, userA.Id, "kc-sid-list-a1", "Desktop", "10.0.1.1");
        UserSession revokedA = SeedSession(host, userA.Id, "kc-sid-list-a2", "OldPhone", "10.0.1.2");
        revokedA.Revoke("OldLogout", host.TimeProvider);
        revokedA.ClearDomainEvents();
        _ = SeedSession(host, userB.Id, "kc-sid-list-b1", "OtherUser", "10.0.1.3");

        using HttpRequestMessage request = new(HttpMethod.Get, "/api/v1/identity/sessions");
        request.Headers.Add(TestHeaderAuthHandler.SubjectHeader, "kc-sub-list-a");

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        ListMySessionsResponse? body = await response.Content.ReadFromJsonAsync<ListMySessionsResponse>(ct);
        Assert.NotNull(body);
        UserSessionDto single = Assert.Single(body.Sessions);
        Assert.Equal(activeA.Id.Value, single.SessionId);
        Assert.Equal("kc-sid-list-a1", single.KeycloakSessionId);
    }

    [Fact]
    public async Task RevokeAllSessions_WritesNotBeforeAndSidsToRedisSynchronously_LogsOutKeycloak_AndEmitsOutbox()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(now, cancellationToken: ct);

        UserProfile userA = SeedProfile(host, "kc-sub-all-a", "alla@orbit.market");
        UserProfile userB = SeedProfile(host, "kc-sub-all-b", "allb@orbit.market");
        UserSession s1 = SeedSession(host, userA.Id, "kc-sid-all-1", "Web", "10.0.2.1");
        UserSession s2 = SeedSession(host, userA.Id, "kc-sid-all-2", "Mobile", "10.0.2.2");
        UserSession otherUserSession = SeedSession(host, userB.Id, "kc-sid-all-other", "Web", "10.0.2.3");

        using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/identity/sessions/revoke-all");
        request.Headers.Add(TestHeaderAuthHandler.SubjectHeader, "kc-sub-all-a");

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        Assert.Equal(SessionStatus.Revoked, s1.Status);
        Assert.Equal(SessionStatus.Revoked, s2.Status);
        Assert.Equal(SessionStatus.Active, otherUserSession.Status);

        Assert.True(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-all-1", ct));
        Assert.True(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-all-2", ct));
        Assert.False(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-all-other", ct));
        Assert.Equal(now, await host.NotBeforeStore.GetNotBeforeAsync("kc-sub-all-a", ct));
        Assert.Equal(["kc-sub-all-a"], host.KeycloakSessionClient.LoggedOutSubjects);
        Assert.Equal(2, host.Outbox.Events.Count);
    }

    [Fact]
    public async Task RevokeSession_WhenKeycloakFails_DoesNotWriteRedisOrCommit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(now, cancellationToken: ct);

        UserProfile userA = SeedProfile(host, "kc-sub-fail", "fail@orbit.market");
        UserSession s1 = SeedSession(host, userA.Id, "kc-sid-fail-1", "Web", "10.0.3.1");
        host.KeycloakSessionClient.NextFailure = Error.Failure("Identity.Keycloak.SessionRevocationFailed", "KC down");

        using IServiceScope scope = host.Services.CreateScope();
        IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
        Result result = await dispatcher.SendAsync(new RevokeSessionCommand("kc-sub-fail", s1.Id.Value), ct);

        Assert.True(result.IsFailure);
        Assert.False(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-fail-1", ct));
        Assert.Empty(host.Outbox.Events);
    }

    private static UserProfile SeedProfile(IdentityEndpointTestHost host, string subjectId, string emailAddress)
    {
        Email email = Email.Create(emailAddress).Value;
        UserProfile profile = UserProfile.Register(subjectId, email, "Test User", null, host.TimeProvider).Value;
        profile.ClearDomainEvents();
        host.Profiles.AddAsync(profile, CancellationToken.None).GetAwaiter().GetResult();
        return profile;
    }

    private static UserSession SeedSession(
        IdentityEndpointTestHost host,
        UserId userId,
        string keycloakSessionId,
        string deviceInfo,
        string ipAddress)
    {
        DateTimeOffset expiresAt = host.TimeProvider.GetUtcNow().AddHours(12);
        UserSession session = UserSession.Start(
            userId,
            keycloakSessionId,
            $"hash-{keycloakSessionId}",
            expiresAt,
            deviceInfo,
            ipAddress,
            host.TimeProvider).Value;
        session.ClearDomainEvents();
        host.Sessions.AddAsync(session, CancellationToken.None).GetAwaiter().GetResult();
        return session;
    }
}
