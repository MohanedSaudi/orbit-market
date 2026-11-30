using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Orbit.Bff.Security;
using Orbit.Bff.Sessions;

using StackExchange.Redis;

using Testcontainers.Redis;

namespace Orbit.Bff.Tests;

public sealed class BffRedisSessionStoreTests
{
    [Fact]
    public async Task SignIn_IssuesOpaqueHostCookie_EncryptsTokensInRedis_AndExposesZeroTokensToBrowser()
    {
        using BffTestHost host = new();
        using HttpClient client = host.CreateBffClient();

        SignedInSession session = await host.SignInAsync(client);

        string hostCookie = Assert.Single(
            session.SetCookieHeaders,
            header => header.StartsWith("__Host-orbit.sid=", StringComparison.Ordinal));

        Assert.Contains("httponly", hostCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", hostCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", hostCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", hostCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", hostCookie, StringComparison.OrdinalIgnoreCase);

        Assert.DoesNotContain(session.AccessToken, hostCookie, StringComparison.Ordinal);
        Assert.DoesNotContain(session.RefreshToken, hostCookie, StringComparison.Ordinal);
        Assert.DoesNotContain(session.IdToken, hostCookie, StringComparison.Ordinal);
        Assert.DoesNotContain("eyJ", hostCookie, StringComparison.Ordinal);

        Assert.Single(host.SessionBackend.StoredTickets);
        byte[] encryptedBytes = host.SessionBackend.StoredTickets.Values.Single();
        string rawStoredText = Encoding.UTF8.GetString(encryptedBytes);
        Assert.DoesNotContain(session.AccessToken, rawStoredText, StringComparison.Ordinal);
        Assert.DoesNotContain(session.RefreshToken, rawStoredText, StringComparison.Ordinal);

        using HttpResponseMessage userResponse = await client.GetAsync(new Uri("/bff/user", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, userResponse.StatusCode);
        string userJson = await userResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.DoesNotContain(session.AccessToken, userJson, StringComparison.Ordinal);
        Assert.DoesNotContain(session.RefreshToken, userJson, StringComparison.Ordinal);
        Assert.DoesNotContain(session.IdToken, userJson, StringComparison.Ordinal);

        using JsonDocument doc = JsonDocument.Parse(userJson);
        Assert.Equal("user-001", doc.RootElement.GetProperty("sub").GetString());
        Assert.Equal("buyer@orbit.eg", doc.RootElement.GetProperty("email").GetString());
        Assert.Equal(session.OidcSessionId, doc.RootElement.GetProperty("sid").GetString());
    }

    [Fact]
    public async Task Logout_PurgesRedisTicket_RevokesSid_AndClearsHostCookie()
    {
        using BffTestHost host = new();
        using HttpClient client = host.CreateBffClient();

        SignedInSession session = await host.SignInAsync(client, oidcSid: "kc-sid-logout-1");
        Assert.Single(host.SessionBackend.StoredTickets);

        using HttpRequestMessage logoutRequest = new(HttpMethod.Post, "/bff/logout");
        logoutRequest.Headers.Add("X-CSRF", "1");
        logoutRequest.Headers.Add("Origin", BffTestHost.TrustedOrigin);

        using HttpResponseMessage logoutResponse = await client.SendAsync(logoutRequest, TestContext.Current.CancellationToken);
        Assert.True(logoutResponse.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.OK or HttpStatusCode.Redirect);

        Assert.Empty(host.SessionBackend.StoredTickets);
        Assert.Contains(session.OidcSessionId, host.SessionBackend.RevokedSids);

        using HttpResponseMessage userAfterLogout = await client.GetAsync(new Uri("/bff/user", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, userAfterLogout.StatusCode);
    }

    [Fact]
    public async Task ProxiedApiRequest_StripsCookie_AttachesBearerToken_AndRefreshesTransparentlyWhenNearExpiry()
    {
        using BffTestHost host = new();
        using HttpClient client = host.CreateBffClient();

        SignedInSession session = await host.SignInAsync(client, accessTokenLifespanSeconds: 300);

        using HttpResponseMessage initialResponse = await client.GetAsync(new Uri("/api/v1/catalog/products", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, initialResponse.StatusCode);

        CapturedDownstreamRequest firstCaptured = Assert.Single(host.DownstreamApi.CapturedRequests);
        Assert.Equal($"Bearer {session.AccessToken}", firstCaptured.AuthorizationHeader);
        Assert.Null(firstCaptured.CookieHeader);
        Assert.Equal(0, host.Keycloak.RefreshCallCount);

        host.DownstreamApi.Clear();
        host.Clock.Advance(TimeSpan.FromSeconds(250));

        using HttpResponseMessage refreshedResponse = await client.GetAsync(new Uri("/api/v1/catalog/products", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, refreshedResponse.StatusCode);

        CapturedDownstreamRequest secondCaptured = Assert.Single(host.DownstreamApi.CapturedRequests);
        Assert.Equal(1, host.Keycloak.RefreshCallCount);
        Assert.Equal(0, host.Keycloak.RefreshReuseDetections);
        Assert.NotEqual($"Bearer {session.AccessToken}", secondCaptured.AuthorizationHeader);
        Assert.Equal($"Bearer {host.Keycloak.LastIssuedAccessToken}", secondCaptured.AuthorizationHeader);
    }

    [Fact]
    public async Task ConcurrentApiRequests_DuringNearExpiry_TriggerSingleFlightRefreshWithZeroReuseDetection()
    {
        using BffTestHost host = new();
        host.Keycloak.RefreshLatency = TimeSpan.FromMilliseconds(80);
        using HttpClient client = host.CreateBffClient();

        SignedInSession session = await host.SignInAsync(client, accessTokenLifespanSeconds: 300);
        host.Clock.Advance(TimeSpan.FromSeconds(250));

        Task<HttpResponseMessage>[] tasks =
        [
            .. Enumerable.Range(0, 10)
                .Select(_ => client.GetAsync(new Uri("/api/v1/catalog/items", UriKind.Relative), TestContext.Current.CancellationToken)),
        ];

        HttpResponseMessage[] responses = await Task.WhenAll(tasks);
        foreach (HttpResponseMessage response in responses)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            response.Dispose();
        }

        Assert.Equal(1, host.Keycloak.RefreshCallCount);
        Assert.Equal(0, host.Keycloak.RefreshReuseDetections);
        Assert.Equal(10, host.DownstreamApi.CapturedRequests.Count);
        Assert.All(
            host.DownstreamApi.CapturedRequests,
            captured =>
            {
                Assert.NotEqual($"Bearer {session.AccessToken}", captured.AuthorizationHeader);
                Assert.Equal($"Bearer {host.Keycloak.LastIssuedAccessToken}", captured.AuthorizationHeader);
            });
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RedisTicketStore_EncryptsRoundTripsAndPurgesAgainstRealRedisContainer()
    {
        await using RedisContainer container = new RedisBuilder("redis:7.4-alpine").Build();
        await container.StartAsync(TestContext.Current.CancellationToken);

        await using ConnectionMultiplexer multiplexer = await ConnectionMultiplexer.ConnectAsync(container.GetConnectionString());
        IDataProtectionProvider dataProtection = DataProtectionProvider.Create("Orbit.Bff.Tests");
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero));
        IOptions<BffSessionOptions> sessionOptions = Options.Create(new BffSessionOptions());

        RedisBffSessionBackend backend = new(multiplexer, sessionOptions);
        RedisTicketStore store = new(backend, dataProtection, clock, sessionOptions, NullLogger<RedisTicketStore>.Instance);

        ClaimsIdentity identity = new(
            [
                new Claim("sub", "user-redis-1"),
                new Claim("sid", "kc-redis-sid-1"),
            ],
            CookieAuthenticationDefaults.AuthenticationScheme);
        AuthenticationProperties props = new() { ExpiresUtc = clock.GetUtcNow().AddMinutes(30) };
        props.StoreTokens([
            new AuthenticationToken { Name = "access_token", Value = "super-secret-access-token" },
            new AuthenticationToken { Name = "refresh_token", Value = "super-secret-refresh-token" },
        ]);

        AuthenticationTicket ticket = new(new ClaimsPrincipal(identity), props, CookieAuthenticationDefaults.AuthenticationScheme);
        string key = await store.StoreAsync(ticket, TestContext.Current.CancellationToken);

        IDatabase db = multiplexer.GetDatabase();
        RedisValue raw = await db.StringGetAsync($"orbit:bff:session:{key}");
        Assert.True(raw.HasValue);
        Assert.DoesNotContain("super-secret-access-token", raw.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("super-secret-refresh-token", raw.ToString(), StringComparison.Ordinal);

        AuthenticationTicket? retrieved = await store.RetrieveAsync(key, TestContext.Current.CancellationToken);
        Assert.NotNull(retrieved);
        Assert.Equal("super-secret-access-token", retrieved.Properties.GetTokenValue("access_token"));
        Assert.Equal("super-secret-refresh-token", retrieved.Properties.GetTokenValue("refresh_token"));

        await store.RevokeByOidcSessionIdAsync("kc-redis-sid-1", TestContext.Current.CancellationToken);

        Assert.Null(await store.RetrieveAsync(key, TestContext.Current.CancellationToken));
        Assert.True(await backend.IsOidcSessionRevokedAsync("kc-redis-sid-1", TestContext.Current.CancellationToken));
    }
}
