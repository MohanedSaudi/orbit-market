using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using Dapper;

using Npgsql;

using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.IntegrationTests.Fixtures;

using StackExchange.Redis;

namespace Orbit.Modules.Identity.IntegrationTests;

[Collection(IdentityTestSuite.Name)]
[Trait("Category", "Integration")]
public sealed class ImmediateLogoutAndRevocationIntegrationTests(IdentityTestFixture fixture)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);
    [Fact]
    public async Task RevokeSession1_RejectsSession1WithinFiveSeconds_KeepsSession2Accepted_AndKillsKeycloakRefreshToken()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        SeededUser user = await fixture.CreateVerifiedUserAsync("revocation-buyer", ct: ct);

        // 1. Establish two independent active Keycloak sessions for the same user.
        KeycloakTokenSet session1 = await fixture.PerformPkceLoginAsync(user.Email, user.Password, acrValues: "1", ct: ct);
        KeycloakTokenSet session2 = await fixture.PerformPkceLoginAsync(user.Email, user.Password, acrValues: "1", ct: ct);
        Assert.NotEqual(session1.SessionId, session2.SessionId);

        Guid session1DbId = await fixture.SeedUserSessionAsync(user.ProfileId, session1.SessionId, session1.RefreshToken, ct);
        _ = await fixture.SeedUserSessionAsync(user.ProfileId, session2.SessionId, session2.RefreshToken, ct);

        using HttpClient api = fixture.CreateApiClient();

        // 2. Confirm both sessions are accepted by Orbit.Api (this also warms the 1.5s local revocation cache).
        using (HttpResponseMessage before1 = await SendBearerGetAsync(api, "/api/v1/identity/profiles/me", session1.AccessToken, ct))
        {
            Assert.Equal(HttpStatusCode.OK, before1.StatusCode);
        }

        using (HttpResponseMessage before2 = await SendBearerGetAsync(api, "/api/v1/identity/profiles/me", session2.AccessToken, ct))
        {
            Assert.Equal(HttpStatusCode.OK, before2.StatusCode);
        }

        // 3. Revoke Session 1 via Orbit.Api (authenticated with Session 2).
        Stopwatch revocationSla = Stopwatch.StartNew();
        using (HttpRequestMessage revokeRequest = new(HttpMethod.Delete, $"/api/v1/identity/sessions/{session1DbId:D}"))
        {
            revokeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session2.AccessToken);
            using HttpResponseMessage revokeResponse = await api.SendAsync(revokeRequest, ct);
            Assert.Equal(HttpStatusCode.NoContent, revokeResponse.StatusCode);
        }

        // 4. Verify Redis holds the synchronous revoked sid key immediately.
        IDatabase redisDb = fixture.Redis.GetDatabase();
        bool revokedInRedis = await redisDb.KeyExistsAsync($"orbit:revoked:sid:{session1.SessionId}");
        Assert.True(revokedInRedis, "Session revocation must write orbit:revoked:sid:<sid> synchronously to Redis.");
        Assert.False(await redisDb.KeyExistsAsync($"orbit:revoked:sid:{session2.SessionId}"));

        // 5. Poll Session 1 token until rejected with 401 — must happen strictly within 5 seconds (1.5s local cache TTL).
        bool rejectedWithinSla = await IdentityTestFixture.PollUntilAsync(
            async () =>
            {
                using HttpResponseMessage probe = await SendBearerGetAsync(api, "/api/v1/identity/profiles/me", session1.AccessToken, ct);
                return probe.StatusCode == HttpStatusCode.Unauthorized;
            },
            timeout: TimeSpan.FromSeconds(5),
            interval: TimeSpan.FromMilliseconds(150),
            ct: ct);

        revocationSla.Stop();
        Assert.True(rejectedWithinSla, $"Session 1 token was not rejected within 5s SLA (elapsed={revocationSla.Elapsed.TotalMilliseconds:F0}ms).");
        Assert.True(revocationSla.Elapsed < TimeSpan.FromSeconds(5), $"Revocation took {revocationSla.Elapsed.TotalSeconds:F2}s, exceeding 5s SLA.");

        // 6. Confirm Session 2 remains accepted after Session 1 revocation.
        using (HttpResponseMessage after2 = await SendBearerGetAsync(api, "/api/v1/identity/profiles/me", session2.AccessToken, ct))
        {
            Assert.Equal(HttpStatusCode.OK, after2.StatusCode);
        }

        // 7. Confirm Session 1 refresh token fails at real Keycloak while Session 2 refresh token still rotates.
        (HttpStatusCode s1RefreshStatus, string s1RefreshBody, _) = await fixture.RefreshTokenAtKeycloakAsync(session1.RefreshToken, ct);
        Assert.Equal(HttpStatusCode.BadRequest, s1RefreshStatus);
        Assert.Contains("invalid_grant", s1RefreshBody, StringComparison.OrdinalIgnoreCase);

        (HttpStatusCode s2RefreshStatus, _, KeycloakTokenSet? s2Rotated) = await fixture.RefreshTokenAtKeycloakAsync(session2.RefreshToken, ct);
        Assert.Equal(HttpStatusCode.OK, s2RefreshStatus);
        Assert.NotNull(s2Rotated);

        // 8. Verify DB session status and SessionRevoked event published to RabbitMQ.
        await using NpgsqlConnection conn = await fixture.OpenDbConnectionAsync(ct);
        string? dbStatus = await conn.ExecuteScalarAsync<string>(
            new CommandDefinition(
                "SELECT status FROM identity.user_sessions WHERE id = @SessionId;",
                new { SessionId = session1DbId },
                cancellationToken: ct));
        Assert.Equal("Revoked", dbStatus);

        await fixture.FlushIdentityOutboxAsync(ct);
        ObservedRabbitMqEvent rabbitEvent = await fixture.WaitForRabbitMqEventAsync(
            ev => ev.EventType == "identity.session-revoked" &&
                  ev.AggregateId == session1DbId.ToString("D"),
            TimeSpan.FromSeconds(10),
            ct);

        SessionRevokedIntegrationEvent? revokedPayload = JsonSerializer.Deserialize<SessionRevokedIntegrationEvent>(
            rabbitEvent.PayloadJson,
            WebJsonOptions);
        Assert.NotNull(revokedPayload);
        Assert.Equal(session1DbId, revokedPayload.SessionId);
        Assert.Equal(session1.SessionId, revokedPayload.KeycloakSessionId);
    }

    private static Task<HttpResponseMessage> SendBearerGetAsync(
        HttpClient client,
        string path,
        string accessToken,
        CancellationToken ct)
    {
        HttpRequestMessage request = new(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client.SendAsync(request, ct);
    }
}
