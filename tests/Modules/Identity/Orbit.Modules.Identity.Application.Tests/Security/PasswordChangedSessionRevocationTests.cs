using System.Net;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Security.RecordPasswordChanged;
using Orbit.Modules.Identity.Application.Tests.TestDoubles;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.Sessions;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.Tests.Security;

public sealed class PasswordChangedSessionRevocationTests
{
    [Fact]
    public async Task RecordPasswordChanged_WithCurrentSession_RevokesAllOtherSessionsAndEmitsPasswordChanged()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(now, cancellationToken: ct);

        UserProfile user = SeedProfile(host, "kc-sub-pw-1", "pw1@orbit.market");
        UserProfile otherUser = SeedProfile(host, "kc-sub-pw-other", "pwother@orbit.market");

        UserSession currentSession = SeedSession(host, user.Id, "kc-sid-current", "Laptop", "198.51.100.1");
        UserSession phoneSession = SeedSession(host, user.Id, "kc-sid-phone", "Phone", "198.51.100.2");
        UserSession tabletSession = SeedSession(host, user.Id, "kc-sid-tablet", "Tablet", "198.51.100.3");
        UserSession unrelatedSession = SeedSession(host, otherUser.Id, "kc-sid-unrelated", "Web", "198.51.100.4");

        using IServiceScope scope = host.Services.CreateScope();
        IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        Result result = await dispatcher.SendAsync(
            new RecordPasswordChangedCommand(
                KeycloakSubjectId: "kc-sub-pw-1",
                CurrentKeycloakSessionId: "kc-sid-current",
                IpAddress: "198.51.100.1"),
            ct);

        Assert.True(result.IsSuccess);

        // Current session and unrelated user's session stay active; all other sessions of the user are revoked.
        Assert.Equal(SessionStatus.Active, currentSession.Status);
        Assert.Equal(SessionStatus.Revoked, phoneSession.Status);
        Assert.Equal("PasswordChanged", phoneSession.RevocationReason);
        Assert.Equal(SessionStatus.Revoked, tabletSession.Status);
        Assert.Equal("PasswordChanged", tabletSession.RevocationReason);
        Assert.Equal(SessionStatus.Active, unrelatedSession.Status);

        Assert.False(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-current", ct));
        Assert.True(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-phone", ct));
        Assert.True(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-tablet", ct));
        Assert.False(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-unrelated", ct));
        Assert.Null(await host.NotBeforeStore.GetNotBeforeAsync("kc-sub-pw-1", ct));

        Assert.Contains("kc-sid-phone", host.KeycloakSessionClient.RevokedSessionIds);
        Assert.Contains("kc-sid-tablet", host.KeycloakSessionClient.RevokedSessionIds);
        Assert.DoesNotContain("kc-sid-current", host.KeycloakSessionClient.RevokedSessionIds);

        CapturedOutboxEvent pwOutbox = Assert.Single(host.Outbox.Events, e => e.EventType == "identity.password-changed");
        PasswordChangedIntegrationEvent pwPayload = Assert.IsType<PasswordChangedIntegrationEvent>(pwOutbox.Payload);
        Assert.Equal(user.Id.Value, pwPayload.UserId);
        Assert.Equal("198.51.100.1", pwPayload.IpAddress);

        Assert.Equal(2, host.Outbox.Events.Count(e => e.EventType == "identity.session-revoked"));
        Assert.DoesNotContain(host.Outbox.Events, e => e.EventType == "identity.security-incident-raised");
    }

    [Fact]
    public async Task RecordPasswordChanged_WithoutCurrentSession_RevokesAllSessionsAndSetsNotBefore()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(now, cancellationToken: ct);

        UserProfile user = SeedProfile(host, "kc-sub-pw-reset", "pwreset@orbit.market");
        UserSession s1 = SeedSession(host, user.Id, "kc-sid-reset-1", "Web", "198.51.100.20");
        UserSession s2 = SeedSession(host, user.Id, "kc-sid-reset-2", "Mobile", "198.51.100.21");

        using IServiceScope scope = host.Services.CreateScope();
        IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        Result result = await dispatcher.SendAsync(
            new RecordPasswordChangedCommand(
                KeycloakSubjectId: "kc-sub-pw-reset",
                CurrentKeycloakSessionId: null,
                IpAddress: "198.51.100.20"),
            ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(SessionStatus.Revoked, s1.Status);
        Assert.Equal(SessionStatus.Revoked, s2.Status);
        Assert.Equal(now, await host.NotBeforeStore.GetNotBeforeAsync("kc-sub-pw-reset", ct));
        Assert.True(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-reset-1", ct));
        Assert.True(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-reset-2", ct));
        Assert.Contains("kc-sub-pw-reset", host.KeycloakSessionClient.LoggedOutSubjects);
        Assert.Single(host.Outbox.Events, e => e.EventType == "identity.password-changed");
    }

    [Fact]
    public async Task SignedKeycloakWebhook_UpdatePassword_RevokesOtherSessionsAndEmitsPasswordChanged()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(now, cancellationToken: ct);

        UserProfile user = SeedProfile(host, "kc-sub-wh-pw", "whpw@orbit.market");
        UserSession currentSession = SeedSession(host, user.Id, "kc-sid-wh-curr", "Desktop", "198.51.100.30");
        UserSession staleSession = SeedSession(host, user.Id, "kc-sid-wh-stale", "OldPhone", "198.51.100.31");

        string body = JsonSerializer.Serialize(new
        {
            id = Guid.CreateVersion7().ToString("D"),
            type = "UPDATE_PASSWORD",
            time = now.ToUnixTimeMilliseconds(),
            userId = "kc-sub-wh-pw",
            sessionId = "kc-sid-wh-curr",
            ipAddress = "198.51.100.30",
        });

        (string signature, string timestamp) = WebhookSigningHelper.Sign(body, now);
        using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/identity/webhooks/keycloak")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-Keycloak-Signature", signature);
        request.Headers.Add("X-Keycloak-Timestamp", timestamp);

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.Equal(SessionStatus.Active, currentSession.Status);
        Assert.Equal(SessionStatus.Revoked, staleSession.Status);
        Assert.True(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-wh-stale", ct));
        Assert.Single(host.Outbox.Events, e => e.EventType == "identity.password-changed");
    }

    private static UserProfile SeedProfile(IdentityEndpointTestHost host, string subjectId, string emailAddress)
    {
        Email email = Email.Create(emailAddress).Value;
        UserProfile profile = UserProfile.Register(subjectId, email, "Password Test User", null, host.TimeProvider).Value;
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
        UserSession session = UserSession.Start(
            userId,
            keycloakSessionId,
            $"hash-{keycloakSessionId}",
            host.TimeProvider.GetUtcNow().AddHours(12),
            deviceInfo,
            ipAddress,
            host.TimeProvider).Value;
        session.ClearDomainEvents();
        host.Sessions.AddAsync(session, CancellationToken.None).GetAwaiter().GetResult();
        return session;
    }
}
