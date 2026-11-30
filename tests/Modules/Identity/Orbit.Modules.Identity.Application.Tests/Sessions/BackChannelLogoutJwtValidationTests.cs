using System.Globalization;
using System.Net;
using System.Security.Cryptography;

using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using Orbit.Modules.Identity.Application.Tests.TestDoubles;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.Sessions;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.Tests.Sessions;

public sealed class BackChannelLogoutJwtValidationTests
{
    [Fact]
    public async Task ValidLogoutToken_RevokesSidInRedisAndDb_AndEmitsSessionRevokedOutbox()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(now, cancellationToken: ct);

        UserProfile profile = SeedProfile(host, "kc-sub-bcl-1", "bcl1@orbit.market");
        UserSession session = SeedSession(host, profile.Id, "kc-sid-bcl-1");

        string logoutToken = CreateLogoutToken(
            host.OidcBackchannelHandler.SigningCredentials,
            issuer: "http://localhost:8080/realms/orbit",
            audience: "orbit-bff",
            subject: "kc-sub-bcl-1",
            sid: "kc-sid-bcl-1",
            now: now);

        using FormUrlEncodedContent body = new([new KeyValuePair<string, string>("logout_token", logoutToken)]);
        using HttpResponseMessage response = await host.Client.PostAsync(new Uri("/api/v1/identity/backchannel-logout", UriKind.Relative), body, ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.True(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-bcl-1", ct));
        Assert.Equal(SessionStatus.Revoked, session.Status);

        CapturedOutboxEvent outboxEvent = Assert.Single(host.Outbox.Events);
        Assert.Equal("identity.session-revoked", outboxEvent.EventType);
        SessionRevokedIntegrationEvent payload = Assert.IsType<SessionRevokedIntegrationEvent>(outboxEvent.Payload);
        Assert.Equal("kc-sid-bcl-1", payload.KeycloakSessionId);
        Assert.Equal("BackChannelLogout", payload.Reason);
    }

    [Fact]
    public async Task ValidLogoutToken_WithSubjectOnly_SetsNotBeforeAndRevokesAllUserSessions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(now, cancellationToken: ct);

        UserProfile profile = SeedProfile(host, "kc-sub-bcl-all", "bclall@orbit.market");
        UserSession s1 = SeedSession(host, profile.Id, "kc-sid-bcl-a");
        UserSession s2 = SeedSession(host, profile.Id, "kc-sid-bcl-b");

        string logoutToken = CreateLogoutToken(
            host.OidcBackchannelHandler.SigningCredentials,
            issuer: "http://localhost:8080/realms/orbit",
            audience: "orbit-bff",
            subject: "kc-sub-bcl-all",
            sid: null,
            now: now);

        using FormUrlEncodedContent body = new([new KeyValuePair<string, string>("logout_token", logoutToken)]);
        using HttpResponseMessage response = await host.Client.PostAsync(new Uri("/api/v1/identity/backchannel-logout", UriKind.Relative), body, ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(now, await host.NotBeforeStore.GetNotBeforeAsync("kc-sub-bcl-all", ct));
        Assert.Equal(SessionStatus.Revoked, s1.Status);
        Assert.Equal(SessionStatus.Revoked, s2.Status);
        Assert.True(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-bcl-a", ct));
        Assert.True(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-bcl-b", ct));
    }

    [Fact]
    public async Task ForgedSignature_RejectsWithUnauthorized_AndLeavesStateUntouched()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(now, cancellationToken: ct);

        UserProfile profile = SeedProfile(host, "kc-sub-forged", "forged@orbit.market");
        UserSession session = SeedSession(host, profile.Id, "kc-sid-forged");

        using RSA attackerRsa = RSA.Create(2048);
        SigningCredentials forgedCreds = new(new RsaSecurityKey(attackerRsa) { KeyId = "orbit-kc-test-kid-1" }, SecurityAlgorithms.RsaSha256);

        string forgedToken = CreateLogoutToken(
            forgedCreds,
            issuer: "http://localhost:8080/realms/orbit",
            audience: "orbit-bff",
            subject: "kc-sub-forged",
            sid: "kc-sid-forged",
            now: now);

        using FormUrlEncodedContent body = new([new KeyValuePair<string, string>("logout_token", forgedToken)]);
        using HttpResponseMessage response = await host.Client.PostAsync(new Uri("/api/v1/identity/backchannel-logout", UriKind.Relative), body, ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-forged", ct));
        Assert.Equal(SessionStatus.Active, session.Status);
        Assert.Empty(host.Outbox.Events);
    }

    [Theory]
    [InlineData("https://evil.example/realms/orbit", "orbit-bff", true, false, false)]
    [InlineData("http://localhost:8080/realms/orbit", "wrong-audience", true, false, false)]
    [InlineData("http://localhost:8080/realms/orbit", "orbit-bff", false, false, false)]
    [InlineData("http://localhost:8080/realms/orbit", "orbit-bff", true, true, false)]
    [InlineData("http://localhost:8080/realms/orbit", "orbit-bff", true, false, true)]
    public async Task InvalidClaims_RejectsLogoutToken_WithoutRevokingSession(
        string issuer,
        string audience,
        bool includeEventClaim,
        bool includeNonce,
        bool expired)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(now, cancellationToken: ct);

        UserProfile profile = SeedProfile(host, "kc-sub-badclaims", "badclaims@orbit.market");
        UserSession session = SeedSession(host, profile.Id, "kc-sid-badclaims");

        DateTimeOffset tokenTime = expired ? now.AddHours(-1) : now;
        string token = CreateLogoutToken(
            host.OidcBackchannelHandler.SigningCredentials,
            issuer: issuer,
            audience: audience,
            subject: "kc-sub-badclaims",
            sid: "kc-sid-badclaims",
            now: tokenTime,
            includeEventClaim: includeEventClaim,
            includeNonce: includeNonce);

        using FormUrlEncodedContent body = new([new KeyValuePair<string, string>("logout_token", token)]);
        using HttpResponseMessage response = await host.Client.PostAsync(new Uri("/api/v1/identity/backchannel-logout", UriKind.Relative), body, ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(await host.SessionRevocationStore.IsSessionRevokedAsync("kc-sid-badclaims", ct));
        Assert.Equal(SessionStatus.Active, session.Status);
    }

    private static string CreateLogoutToken(
        SigningCredentials credentials,
        string issuer,
        string audience,
        string? subject,
        string? sid,
        DateTimeOffset now,
        bool includeEventClaim = true,
        bool includeNonce = false)
    {
        Dictionary<string, object> claims = new(StringComparer.Ordinal)
        {
            [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString("N"),
            [JwtRegisteredClaimNames.Iat] = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
        };

        if (subject is not null)
        {
            claims[JwtRegisteredClaimNames.Sub] = subject;
        }

        if (sid is not null)
        {
            claims["sid"] = sid;
        }

        if (includeEventClaim)
        {
            claims["events"] = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["http://schemas.openid.net/event/backchannel-logout"] = new Dictionary<string, object>()
            };
        }

        if (includeNonce)
        {
            claims[JwtRegisteredClaimNames.Nonce] = "forbidden-nonce";
        }

        SecurityTokenDescriptor descriptor = new()
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = now.AddMinutes(5).UtcDateTime,
            Claims = claims,
            SigningCredentials = credentials,
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    private static UserProfile SeedProfile(IdentityEndpointTestHost host, string subjectId, string emailAddress)
    {
        Email email = Email.Create(emailAddress).Value;
        UserProfile profile = UserProfile.Register(subjectId, email, "Test User", null, host.TimeProvider).Value;
        profile.ClearDomainEvents();
        host.Profiles.AddAsync(profile, CancellationToken.None).GetAwaiter().GetResult();
        return profile;
    }

    private static UserSession SeedSession(IdentityEndpointTestHost host, UserId userId, string sid)
    {
        UserSession session = UserSession.Start(
            userId,
            sid,
            $"hash-{sid}",
            host.TimeProvider.GetUtcNow().AddHours(12),
            "Device",
            "10.0.0.5",
            host.TimeProvider).Value;
        session.ClearDomainEvents();
        host.Sessions.AddAsync(session, CancellationToken.None).GetAwaiter().GetResult();
        return session;
    }
}
