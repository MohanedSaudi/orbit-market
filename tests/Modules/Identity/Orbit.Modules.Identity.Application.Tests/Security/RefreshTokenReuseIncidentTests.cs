using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Security.ListSecurityEvents;
using Orbit.Modules.Identity.Application.Security.RaiseSecurityIncident;
using Orbit.Modules.Identity.Application.Security.RecordAccountLocked;
using Orbit.Modules.Identity.Application.Security.RecordMfaEnrolled;
using Orbit.Modules.Identity.Application.Tests.TestDoubles;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.Security;
using Orbit.Modules.Identity.Domain.Sessions;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.Tests.Security;

public sealed class RefreshTokenReuseIncidentTests
{
    [Fact]
    public async Task RefreshTokenReuse_RevokesSessionInDbAndRedis_AndEmitsSecurityIncidentRaisedAndSessionRevoked()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(now, cancellationToken: ct);

        UserProfile user = SeedProfile(host, "kc-sub-reuse-1", "reuse1@orbit.market");
        UserSession targetSession = SeedSession(host, user.Id, "kc-sid-reuse-target", "Chrome", "203.0.113.5");
        UserSession otherSession = SeedSession(host, user.Id, "kc-sid-reuse-other", "Safari", "203.0.113.6");

        using IServiceScope scope = host.Services.CreateScope();
        IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        Result<Guid> result = await dispatcher.SendAsync(
            new RaiseSecurityIncidentCommand(
                KeycloakSubjectId: "kc-sub-reuse-1",
                EventType: SecurityEventTypes.RefreshTokenReuse,
                Severity: IncidentSeverity.Critical,
                Summary: "Rotated refresh token presented again",
                KeycloakSessionId: "kc-sid-reuse-target",
                IpAddress: "203.0.113.5",
                UserAgent: "Mozilla/5.0"),
            ct);

        Assert.True(result.IsSuccess);
        Assert.NotEqual(Guid.Empty, result.Value);

        // Target session is revoked in DB, Redis, and Keycloak; unrelated device stays active.
        Assert.Equal(SessionStatus.Revoked, targetSession.Status);
        Assert.Equal("RefreshTokenReuseDetected", targetSession.RevocationReason);
        Assert.Equal(SessionStatus.Active, otherSession.Status);
        Assert.True(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-reuse-target", ct));
        Assert.False(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-reuse-other", ct));
        Assert.Contains("kc-sid-reuse-target", host.KeycloakSessionClient.RevokedSessionIds);

        // SecurityIncident is persisted and outbox receives SecurityIncidentRaised + SessionRevoked.
        SecurityIncident incident = Assert.Single(host.SecurityIncidents.Incidents);
        Assert.Equal(result.Value, incident.Id.Value);
        Assert.Equal(user.Id, incident.UserId);
        Assert.Equal(targetSession.Id, incident.SessionId);
        Assert.Equal(IncidentSeverity.Critical, incident.Severity);
        Assert.Equal(SecurityEventTypes.RefreshTokenReuse, incident.Event.EventType);

        CapturedOutboxEvent incidentOutbox = Assert.Single(host.Outbox.Events, e => e.EventType == "identity.security-incident-raised");
        SecurityIncidentRaisedIntegrationEvent incidentPayload = Assert.IsType<SecurityIncidentRaisedIntegrationEvent>(incidentOutbox.Payload);
        Assert.Equal(incident.Id.Value, incidentPayload.IncidentId);
        Assert.Equal(user.Id.Value, incidentPayload.UserId);
        Assert.Equal(targetSession.Id.Value, incidentPayload.SessionId);
        Assert.Equal(nameof(IncidentSeverity.Critical), incidentPayload.Severity);
        Assert.Equal(SecurityEventTypes.RefreshTokenReuse, incidentPayload.EventType);

        CapturedOutboxEvent sessionOutbox = Assert.Single(host.Outbox.Events, e => e.EventType == "identity.session-revoked");
        SessionRevokedIntegrationEvent sessionPayload = Assert.IsType<SessionRevokedIntegrationEvent>(sessionOutbox.Payload);
        Assert.Equal(targetSession.Id.Value, sessionPayload.SessionId);
        Assert.Equal("kc-sid-reuse-target", sessionPayload.KeycloakSessionId);
    }

    [Fact]
    public async Task RefreshTokenReuse_WithoutSessionId_RevokesAllUserSessionsInDbAndNotBeforeStore()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(now, cancellationToken: ct);

        UserProfile user = SeedProfile(host, "kc-sub-reuse-nosid", "reusenosid@orbit.market");
        UserSession s1 = SeedSession(host, user.Id, "kc-sid-ns-1", "Web", "203.0.113.10");
        UserSession s2 = SeedSession(host, user.Id, "kc-sid-ns-2", "Mobile", "203.0.113.11");

        using IServiceScope scope = host.Services.CreateScope();
        IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        Result<Guid> result = await dispatcher.SendAsync(
            new RaiseSecurityIncidentCommand(
                KeycloakSubjectId: "kc-sub-reuse-nosid",
                EventType: SecurityEventTypes.RefreshTokenReuse,
                Severity: IncidentSeverity.Critical,
                Summary: "Refresh token reuse detected without session id"),
            ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(SessionStatus.Revoked, s1.Status);
        Assert.Equal(SessionStatus.Revoked, s2.Status);
        Assert.Equal(now, await host.NotBeforeStore.GetNotBeforeAsync("kc-sub-reuse-nosid", ct));
        Assert.True(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-ns-1", ct));
        Assert.True(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-ns-2", ct));
        Assert.Single(host.Outbox.Events, e => e.EventType == "identity.security-incident-raised");
    }

    [Fact]
    public async Task SignedKeycloakWebhook_RefreshTokenError_TriggersSessionRevocationAndSecurityIncident()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(now, cancellationToken: ct);

        UserProfile user = SeedProfile(host, "kc-sub-wh-reuse", "whreuse@orbit.market");
        UserSession session = SeedSession(host, user.Id, "kc-sid-wh-reuse", "Edge", "198.51.100.42");

        string body = JsonSerializer.Serialize(new
        {
            id = Guid.CreateVersion7().ToString("D"),
            type = "REFRESH_TOKEN_ERROR",
            time = now.ToUnixTimeMilliseconds(),
            userId = "kc-sub-wh-reuse",
            sessionId = "kc-sid-wh-reuse",
            ipAddress = "198.51.100.42",
            error = "invalid_grant",
            details = new
            {
                reason = "Refresh token reused",
            },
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

        Assert.Equal(SessionStatus.Revoked, session.Status);
        Assert.True(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-wh-reuse", ct));
        Assert.Single(host.Outbox.Events, e => e.EventType == "identity.security-incident-raised");
    }

    [Fact]
    public async Task RecordMfaEnrolled_EmitsMfaEnrolledIntegrationEvent_WithoutSecurityIncidentAlert()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(now, cancellationToken: ct);

        UserProfile user = SeedProfile(host, "kc-sub-mfa", "mfa@orbit.market");

        using IServiceScope scope = host.Services.CreateScope();
        IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        Result result = await dispatcher.SendAsync(
            new RecordMfaEnrolledCommand("kc-sub-mfa", "TOTP", "198.51.100.7", "Chrome"),
            ct);

        Assert.True(result.IsSuccess);

        CapturedOutboxEvent mfaEvent = Assert.Single(host.Outbox.Events, e => e.EventType == "identity.mfa-enrolled");
        MfaEnrolledIntegrationEvent payload = Assert.IsType<MfaEnrolledIntegrationEvent>(mfaEvent.Payload);
        Assert.Equal(user.Id.Value, payload.UserId);
        Assert.Equal("TOTP", payload.FactorType);

        // MFA enrollment is a normal audit event, not a security incident alert.
        Assert.DoesNotContain(host.Outbox.Events, e => e.EventType == "identity.security-incident-raised");
    }

    [Fact]
    public async Task RecordAccountLocked_PersistsHighIncident_AndEmitsAccountLockedAndSecurityIncident()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(now, cancellationToken: ct);

        UserProfile user = SeedProfile(host, "kc-sub-locked", "locked@orbit.market");

        using IServiceScope scope = host.Services.CreateScope();
        IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        Result<Guid> result = await dispatcher.SendAsync(
            new RecordAccountLockedCommand("kc-sub-locked", "Brute-force threshold reached", "203.0.113.99"),
            ct);

        Assert.True(result.IsSuccess);
        CapturedOutboxEvent lockedOutbox = Assert.Single(host.Outbox.Events, e => e.EventType == "identity.account-locked");
        AccountLockedIntegrationEvent lockedPayload = Assert.IsType<AccountLockedIntegrationEvent>(lockedOutbox.Payload);
        Assert.Equal(user.Id.Value, lockedPayload.UserId);
        Assert.Equal("Brute-force threshold reached", lockedPayload.Reason);
        Assert.Equal("203.0.113.99", lockedPayload.IpAddress);

        Assert.Single(host.Outbox.Events, e => e.EventType == "identity.security-incident-raised");
    }

    [Fact]
    public async Task ListSecurityEventsEndpoint_RequiresAdminRole_AndInternalCommandsAreNotExposedAsPublicEndpoints()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(now, cancellationToken: ct);

        UserProfile user = SeedProfile(host, "kc-sub-audit", "audit@orbit.market");
        using (IServiceScope scope = host.Services.CreateScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            await dispatcher.SendAsync(new RecordMfaEnrolledCommand("kc-sub-audit", "WebAuthn"), ct);
        }

        // Buyer -> 403 Forbidden
        using HttpRequestMessage buyerRequest = new(HttpMethod.Get, "/api/v1/identity/security-events");
        buyerRequest.Headers.Add(TestHeaderAuthHandler.SubjectHeader, "kc-sub-buyer");
        buyerRequest.Headers.Add(TestHeaderAuthHandler.RolesHeader, "Buyer");
        using HttpResponseMessage buyerResponse = await host.Client.SendAsync(buyerRequest, ct);
        Assert.Equal(HttpStatusCode.Forbidden, buyerResponse.StatusCode);

        // Admin -> 200 OK with security events
        using HttpRequestMessage adminRequest = new(HttpMethod.Get, $"/api/v1/identity/security-events?userId={user.Id.Value:D}");
        adminRequest.Headers.Add(TestHeaderAuthHandler.SubjectHeader, "kc-sub-admin");
        adminRequest.Headers.Add(TestHeaderAuthHandler.RolesHeader, "Admin");
        using HttpResponseMessage adminResponse = await host.Client.SendAsync(adminRequest, ct);
        Assert.Equal(HttpStatusCode.OK, adminResponse.StatusCode);

        ListSecurityEventsResponse? payload = await adminResponse.Content.ReadFromJsonAsync<ListSecurityEventsResponse>(ct);
        Assert.NotNull(payload);
        var item = Assert.Single(payload.Items);
        Assert.Equal(user.Id.Value, item.UserId);
        Assert.Equal(SecurityEventTypes.MfaEnrolled, item.Event.EventType);

        // AR-04: Internal commands must not be exposed as public client POST routes.
        foreach (string forbiddenRoute in new[]
                 {
                     "/api/v1/identity/security-events",
                     "/api/v1/identity/security/incidents",
                     "/api/v1/identity/security/password-changed",
                     "/api/v1/identity/security/mfa-enrolled",
                     "/api/v1/identity/security/account-locked",
                 })
        {
            using HttpRequestMessage postAttempt = new(HttpMethod.Post, forbiddenRoute)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            };
            postAttempt.Headers.Add(TestHeaderAuthHandler.SubjectHeader, "kc-sub-admin");
            postAttempt.Headers.Add(TestHeaderAuthHandler.RolesHeader, "Admin");

            using HttpResponseMessage postResp = await host.Client.SendAsync(postAttempt, ct);
            Assert.True(
                postResp.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed,
                $"Expected 404/405 for internal route {forbiddenRoute}, got {(int)postResp.StatusCode}");
        }
    }

    private static UserProfile SeedProfile(IdentityEndpointTestHost host, string subjectId, string emailAddress)
    {
        Email email = Email.Create(emailAddress).Value;
        UserProfile profile = UserProfile.Register(subjectId, email, "Security Test User", null, host.TimeProvider).Value;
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
