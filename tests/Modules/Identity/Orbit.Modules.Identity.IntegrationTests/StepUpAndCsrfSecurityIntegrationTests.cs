using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;

using Microsoft.AspNetCore.Mvc;

using Orbit.Modules.Identity.IntegrationTests.Fixtures;

using StackExchange.Redis;

using Testcontainers.Redis;

namespace Orbit.Modules.Identity.IntegrationTests;

[Collection(IdentityTestSuite.Name)]
[Trait("Category", "Integration")]
public sealed class StepUpAndCsrfSecurityIntegrationTests(IdentityTestFixture fixture)
{
    [Fact]
    public async Task StepUpEndpoint_RejectsPasswordOnlyAcr1With401Header_AndAcceptsMfaAcr2Token()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpClient api = fixture.CreateApiClient();

        // 1. Password-only user -> real Keycloak 26 token with acr=1 -> 401 with insufficient_user_authentication header.
        SeededUser passwordUser = await fixture.CreateVerifiedUserAsync("stepup-pw-user", ct: ct);
        KeycloakTokenSet acr1Tokens = await fixture.PerformPkceLoginAsync(passwordUser.Email, passwordUser.Password, acrValues: "1", ct: ct);
        Assert.Equal("1", acr1Tokens.Acr);

        using (HttpRequestMessage acr1Request = new(HttpMethod.Get, IdentityTestFixture.TestStepUpPath))
        {
            acr1Request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acr1Tokens.AccessToken);
            using HttpResponseMessage acr1Response = await api.SendAsync(acr1Request, ct);

            Assert.Equal(HttpStatusCode.Unauthorized, acr1Response.StatusCode);
            string wwwAuth = string.Join(", ", acr1Response.Headers.WwwAuthenticate.Select(h => h.ToString()));
            Assert.Contains("insufficient_user_authentication", wwwAuth, StringComparison.Ordinal);
            Assert.Contains("acr_values=\"2\"", wwwAuth, StringComparison.Ordinal);
            Assert.Contains("max_age=\"300\"", wwwAuth, StringComparison.Ordinal);

            ProblemDetails? problem = await acr1Response.Content.ReadFromJsonAsync<ProblemDetails>(ct);
            Assert.NotNull(problem);
            Assert.Equal(401, problem.Status);
            Assert.Equal("insufficient_user_authentication", problem.Extensions["error"]?.ToString());
        }

        // 2. TOTP-enrolled MFA user -> real Keycloak 26 step-up login with acr_values=2&max_age=300 -> 200 OK.
        SeededUser mfaUser = await fixture.CreateVerifiedUserAsync(
            "stepup-mfa-user",
            requiredActions: ["CONFIGURE_TOTP"],
            ct: ct);
        KeycloakTokenSet acr2Tokens = await fixture.EnrollTotpAndStepUpLoginAsync(mfaUser.Email, mfaUser.Password, ct: ct);
        Assert.Equal("2", acr2Tokens.Acr);

        using (HttpRequestMessage acr2Request = new(HttpMethod.Get, IdentityTestFixture.TestStepUpPath))
        {
            acr2Request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acr2Tokens.AccessToken);
            using HttpResponseMessage acr2Response = await api.SendAsync(acr2Request, ct);

            string body = await acr2Response.Content.ReadAsStringAsync(ct);
            Assert.True(
                acr2Response.StatusCode == HttpStatusCode.OK,
                $"Expected 200 OK for acr=2 token (acr={acr2Tokens.Acr}, auth_time={acr2Tokens.AuthTime}), got {(int)acr2Response.StatusCode}: {body}");
        }
    }

    [Fact]
    public async Task Bff_EnforcesHardenedHostCookie_AndRejectsMissingCsrfOrForeignOriginWith403()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        SeededUser user = await fixture.CreateVerifiedUserAsync("csrf-buyer", ct: ct);

        using HttpClient bffClient = fixture.CreateBffClient(handleCookies: true);
        BffSignInResult signIn = await fixture.SignInViaBffAsync(bffClient, user.Email, user.Password, ct: ct);

        // 1. Session cookie hardening assertions: __Host-, HttpOnly, Secure, Path=/, SameSite, no Domain, no raw JWTs.
        string hostCookie = Assert.Single(
            signIn.SetCookieHeaders,
            header => header.StartsWith("__Host-orbit.sid=", StringComparison.Ordinal));

        Assert.Contains("httponly", hostCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", hostCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", hostCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", hostCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", hostCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(signIn.AccessToken, hostCookie, StringComparison.Ordinal);
        Assert.DoesNotContain(signIn.RefreshToken, hostCookie, StringComparison.Ordinal);
        Assert.DoesNotContain("eyJ", hostCookie, StringComparison.Ordinal);

        // Verify Redis stores encrypted bytes (no plaintext tokens).
        IDatabase redisDb = fixture.Redis.GetDatabase();
        RedisValue encryptedTicket = await redisDb.StringGetAsync($"orbit:bff:session:{signIn.SessionKey}");
        Assert.True(encryptedTicket.HasValue);
        string rawStored = Encoding.UTF8.GetString((byte[])encryptedTicket!);
        Assert.DoesNotContain(signIn.AccessToken, rawStored, StringComparison.Ordinal);
        Assert.DoesNotContain(signIn.RefreshToken, rawStored, StringComparison.Ordinal);

        // 2. Mutating request without X-CSRF header (even with trusted Origin) -> 403 Forbidden.
        using (HttpRequestMessage missingCsrf = new(HttpMethod.Post, "/bff/logout"))
        {
            missingCsrf.Headers.Add("Origin", IdentityTestFixture.BffOrigin);
            using HttpResponseMessage resp = await bffClient.SendAsync(missingCsrf, ct);
            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
            ProblemDetails? problem = await resp.Content.ReadFromJsonAsync<ProblemDetails>(ct);
            Assert.NotNull(problem);
            Assert.Equal(403, problem.Status);
        }

        // 3. Mutating request with valid X-CSRF header but foreign Origin -> 403 Forbidden.
        using (HttpRequestMessage foreignOrigin = new(HttpMethod.Post, "/bff/logout"))
        {
            foreignOrigin.Headers.Add("X-CSRF", "1");
            foreignOrigin.Headers.Add("Origin", "https://evil.attacker.example");
            using HttpResponseMessage resp = await bffClient.SendAsync(foreignOrigin, ct);
            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        }

        // 4. Mutating request with valid X-CSRF and trusted Origin -> succeeds (204 NoContent) and revokes session.
        using (HttpRequestMessage validLogout = new(HttpMethod.Post, "/bff/logout"))
        {
            validLogout.Headers.Add("X-CSRF", "1");
            validLogout.Headers.Add("Origin", IdentityTestFixture.BffOrigin);
            using HttpResponseMessage resp = await bffClient.SendAsync(validLogout, ct);
            Assert.Equal(HttpStatusCode.NoContent, resp.StatusCode);
        }
    }

    [Fact]
    public async Task RedisOutage_FailsClosedWith503OnPaymentTaggedRoute_AndFailsOpenOnReadRoute()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        SeededUser user = await fixture.CreateVerifiedUserAsync("redis-failclosed-buyer", ct: ct);

        // Two distinct real Keycloak tokens so the second request after Redis stops is not served from the 1.5s local cache.
        KeycloakTokenSet tokenBeforeOutage = await fixture.PerformPkceLoginAsync(user.Email, user.Password, acrValues: "1", ct: ct);
        KeycloakTokenSet tokenDuringOutage = await fixture.PerformPkceLoginAsync(user.Email, user.Password, acrValues: "1", ct: ct);

        // Dedicated real Redis container so stopping it never interferes with other tests.
        await using RedisContainer dedicatedRedis = new RedisBuilder("redis:7.4-alpine").Build();
        await dedicatedRedis.StartAsync(ct);

        string redisConn = $"{dedicatedRedis.GetConnectionString()},connectTimeout=500,syncTimeout=500,asyncTimeout=500,abortConnect=false";
        await using OrbitApiWebApplicationFactory isolatedApiFactory = fixture.CreateIsolatedApiFactory(redisConn);
        using HttpClient api = isolatedApiFactory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(IdentityTestFixture.ApiInternalBaseAddress),
            AllowAutoRedirect = false,
        });

        // 1. While Redis is healthy, payment-tagged route returns 200 OK.
        using (HttpRequestMessage healthyReq = new(HttpMethod.Get, IdentityTestFixture.TestPaymentFailClosedPath))
        {
            healthyReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenBeforeOutage.AccessToken);
            using HttpResponseMessage healthyResp = await api.SendAsync(healthyReq, ct);
            Assert.Equal(HttpStatusCode.OK, healthyResp.StatusCode);
        }

        // 2. Stop the real Redis container -> payment-tagged route MUST fail closed with 503 Service Unavailable.
        await dedicatedRedis.StopAsync(ct);

        using (HttpRequestMessage failClosedReq = new(HttpMethod.Get, IdentityTestFixture.TestPaymentFailClosedPath))
        {
            failClosedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenDuringOutage.AccessToken);
            using HttpResponseMessage failClosedResp = await api.SendAsync(failClosedReq, ct);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, failClosedResp.StatusCode);

            ProblemDetails? problem = await failClosedResp.Content.ReadFromJsonAsync<ProblemDetails>(ct);
            Assert.NotNull(problem);
            Assert.Equal(503, problem.Status);
            Assert.Equal("Identity.Session.RevocationStoreUnavailable", problem.Extensions["code"]?.ToString());
        }

        // 3. Non-payment read route fails open with 200 OK while Redis is unavailable.
        using (HttpRequestMessage readReq = new(HttpMethod.Get, "/api/v1/identity/profiles/me"))
        {
            readReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenDuringOutage.AccessToken);
            using HttpResponseMessage readResp = await api.SendAsync(readReq, ct);
            Assert.Equal(HttpStatusCode.OK, readResp.StatusCode);
        }
    }
}
