using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using Dapper;

using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using Npgsql;

using Orbit.Modules.Identity.IntegrationTests.Fixtures;

using StackExchange.Redis;

namespace Orbit.Modules.Identity.IntegrationTests;

[Collection(IdentityTestSuite.Name)]
[Trait("Category", "Integration")]
public sealed class SupportImpersonationDualAuditIntegrationTests(IdentityTestFixture fixture)
{
    [Fact]
    public async Task SupportImpersonation_BlocksBankAndPasswordWith403_AndCapturesBothIdsInAuditStream()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        SeededUser support = await fixture.CreateVerifiedUserAsync("imp-support", realmRoles: ["Support"], ct: ct);
        SeededUser buyer = await fixture.CreateVerifiedUserAsync("imp-buyer", realmRoles: ["Buyer"], ct: ct);

        // 1. Non-support buyer cannot start impersonation -> 403 Forbidden.
        using (HttpClient buyerBff = fixture.CreateBffClient())
        {
            await fixture.SignInViaBffAsync(buyerBff, buyer.Email, buyer.Password, ct: ct);
            using HttpResponseMessage forbiddenStart = await SendBffJsonAsync(
                buyerBff,
                HttpMethod.Post,
                "/bff/impersonation/start",
                new { targetUserId = buyer.ProfileId, reason = "Unauthorized attempt" },
                ct);
            Assert.Equal(HttpStatusCode.Forbidden, forbiddenStart.StatusCode);
        }

        // 2. Support agent signs in via real Keycloak OIDC PKCE through Orbit.Bff and starts impersonation.
        using HttpClient supportBff = fixture.CreateBffClient();
        BffSignInResult supportSession = await fixture.SignInViaBffAsync(supportBff, support.Email, support.Password, ct: ct);

        Guid impersonationId;
        using (HttpResponseMessage startResp = await SendBffJsonAsync(
            supportBff,
            HttpMethod.Post,
            "/bff/impersonation/start",
            new { targetUserId = buyer.ProfileId, reason = "Investigate order delivery #409" },
            ct))
        {
            string startBody = await startResp.Content.ReadAsStringAsync(ct);
            Assert.True(startResp.StatusCode == HttpStatusCode.OK, $"Expected 200 OK starting impersonation, got {(int)startResp.StatusCode}: {startBody}");
            using JsonDocument doc = JsonDocument.Parse(startBody);
            impersonationId = doc.RootElement.GetProperty("impersonationId").GetGuid();
            Assert.Equal(support.KeycloakSubjectId, doc.RootElement.GetProperty("actorId").GetString());
            Assert.Equal(buyer.KeycloakSubjectId, doc.RootElement.GetProperty("subjectId").GetString());
        }

        // 3. /bff/user and proxied /bff/api/v1/identity/profiles/me resolve buyer identity while exposing dual IDs.
        using (JsonDocument userDoc = JsonDocument.Parse(await supportBff.GetStringAsync("/bff/user", ct)))
        {
            Assert.True(userDoc.RootElement.GetProperty("isImpersonating").GetBoolean());
            Assert.Equal(support.KeycloakSubjectId, userDoc.RootElement.GetProperty("actorId").GetString());
            Assert.Equal(buyer.KeycloakSubjectId, userDoc.RootElement.GetProperty("subjectId").GetString());
        }

        using (HttpResponseMessage profileResp = await supportBff.GetAsync("/bff/api/v1/identity/profiles/me", ct))
        {
            Assert.Equal(HttpStatusCode.OK, profileResp.StatusCode);
            using JsonDocument profileDoc = JsonDocument.Parse(await profileResp.Content.ReadAsStringAsync(ct));
            Assert.Equal(buyer.Email, profileDoc.RootElement.GetProperty("email").GetString());
        }

        // 4. Bank & password edits through BFF are blocked with 403 Forbidden.
        using (HttpResponseMessage bankResp = await SendBffJsonAsync(
            supportBff,
            HttpMethod.Put,
            $"/bff/api/v1/payments/vendors/{buyer.ProfileId:D}/bank-details",
            new { iban = "EG380019000500000000263180002" },
            ct))
        {
            AssertBlocked403(bankResp, await bankResp.Content.ReadFromJsonAsync<ProblemDetails>(ct), "bank");
        }

        using (HttpResponseMessage pwResp = await SendBffJsonAsync(
            supportBff,
            HttpMethod.Post,
            "/bff/api/v1/identity/profiles/me/change-password",
            new { currentPassword = "old", newPassword = "new" },
            ct))
        {
            AssertBlocked403(pwResp, await pwResp.Content.ReadFromJsonAsync<ProblemDetails>(ct), "password");
        }

        // 5. Defense-in-depth: direct Orbit.Api calls bypassing BFF also block bank & password edits with 403.
        string directImpToken = CreateImpersonationToken(support.KeycloakSubjectId, buyer.KeycloakSubjectId, buyer.ProfileId, impersonationId);
        using (HttpClient api = fixture.CreateApiClient())
        {
            using HttpResponseMessage directBank = await SendApiBypassAsync(
                api,
                HttpMethod.Put,
                $"/api/v1/payments/vendors/{buyer.ProfileId:D}/bank-details",
                supportSession.AccessToken,
                directImpToken,
                new { iban = "EG380019000500000000263180002" },
                ct);
            Assert.Equal(HttpStatusCode.Forbidden, directBank.StatusCode);

            using HttpResponseMessage directPw = await SendApiBypassAsync(
                api,
                HttpMethod.Post,
                "/api/v1/identity/profiles/me/change-password",
                supportSession.AccessToken,
                directImpToken,
                new { currentPassword = "old", newPassword = "new" },
                ct);
            Assert.Equal(HttpStatusCode.Forbidden, directPw.StatusCode);
        }

        // 6. Stop impersonation restores support agent session and audits end.
        using (HttpResponseMessage stopResp = await SendBffJsonAsync(
            supportBff,
            HttpMethod.Post,
            "/bff/impersonation/stop",
            new { endReason = "TicketResolved" },
            ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, stopResp.StatusCode);
        }

        using (JsonDocument postStopUser = JsonDocument.Parse(await supportBff.GetStringAsync("/bff/user", ct)))
        {
            Assert.False(postStopUser.RootElement.GetProperty("isImpersonating").GetBoolean());
            Assert.Equal(support.KeycloakSubjectId, postStopUser.RootElement.GetProperty("sub").GetString());
        }

        // 7. Verify Redis Stream 'orbit:audit:impersonation' and PostgreSQL security_events captured both IDs.
        IDatabase redisDb = fixture.Redis.GetDatabase();
        StreamEntry[] streamEntries = await redisDb.StreamRangeAsync("orbit:audit:impersonation");
        List<Dictionary<string, string>> impEvents =
        [
            .. streamEntries
                .Select(e => e.Values.ToDictionary(v => v.Name.ToString(), v => v.Value.ToString(), StringComparer.Ordinal))
                .Where(d => d.TryGetValue("impersonation_id", out string? id) && string.Equals(id, impersonationId.ToString("D"), StringComparison.Ordinal)),
        ];

        Assert.Contains(impEvents, e => e["event_type"] == "impersonation.started" && HasBothIds(e, support.KeycloakSubjectId, buyer.KeycloakSubjectId));
        Assert.Contains(impEvents, e => e["event_type"] == "impersonation.request" && e["path"] == "/bff/api/v1/identity/profiles/me" && HasBothIds(e, support.KeycloakSubjectId, buyer.KeycloakSubjectId));
        Assert.Contains(impEvents, e => e["event_type"] == "impersonation.mutation_blocked" && e["detail"] == "bank" && e["status_code"] == "403" && HasBothIds(e, support.KeycloakSubjectId, buyer.KeycloakSubjectId));
        Assert.Contains(impEvents, e => e["event_type"] == "impersonation.mutation_blocked" && e["detail"] == "password" && e["status_code"] == "403" && HasBothIds(e, support.KeycloakSubjectId, buyer.KeycloakSubjectId));
        Assert.Contains(impEvents, e => e["event_type"] == "impersonation.ended" && HasBothIds(e, support.KeycloakSubjectId, buyer.KeycloakSubjectId));

        await using NpgsqlConnection conn = await fixture.OpenDbConnectionAsync(ct);
        string? pgSummary = await conn.ExecuteScalarAsync<string>(
            new CommandDefinition(
                "SELECT event_summary FROM identity.security_incidents WHERE event_type = 'ImpersonationStarted' AND event_summary LIKE @Pattern LIMIT 1;",
                new { Pattern = $"%impersonation_id={impersonationId:D}%" },
                cancellationToken: ct));
        Assert.NotNull(pgSummary);
        Assert.Contains($"actor_id={support.KeycloakSubjectId}", pgSummary, StringComparison.Ordinal);
        Assert.Contains($"subject_id={buyer.KeycloakSubjectId}", pgSummary, StringComparison.Ordinal);
    }

    private static bool HasBothIds(Dictionary<string, string> entry, string actorId, string subjectId) =>
        entry.TryGetValue("actor_id", out string? actualActor) &&
        entry.TryGetValue("subject_id", out string? actualSubject) &&
        string.Equals(actualActor, actorId, StringComparison.Ordinal) &&
        string.Equals(actualSubject, subjectId, StringComparison.Ordinal);

    private static void AssertBlocked403(HttpResponseMessage response, ProblemDetails? problem, string expectedGuardrail)
    {
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.NotNull(problem);
        Assert.Equal("Identity.Impersonation.MutationBlocked", problem.Extensions["code"]?.ToString());
        Assert.Equal(expectedGuardrail, problem.Extensions["guardrail"]?.ToString());
    }

    private static async Task<HttpResponseMessage> SendBffJsonAsync(HttpClient bffClient, HttpMethod method, string path, object body, CancellationToken ct)
    {
        using HttpRequestMessage req = new(method, path) { Content = JsonContent.Create(body) };
        req.Headers.Add("X-CSRF", "1");
        req.Headers.Add("Origin", IdentityTestFixture.BffOrigin);
        return await bffClient.SendAsync(req, ct);
    }

    private static async Task<HttpResponseMessage> SendApiBypassAsync(
        HttpClient apiClient,
        HttpMethod method,
        string path,
        string bearerToken,
        string impersonationToken,
        object body,
        CancellationToken ct)
    {
        using HttpRequestMessage req = new(method, path) { Content = JsonContent.Create(body) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        req.Headers.Add("X-Orbit-Impersonation-Token", impersonationToken);
        return await apiClient.SendAsync(req, ct);
    }

    private static string CreateImpersonationToken(string actorId, string subjectId, Guid subjectUserId, Guid impersonationId)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        SymmetricSecurityKey key = new(Encoding.UTF8.GetBytes(IdentityTestFixture.ImpersonationSigningSecret));
        SecurityTokenDescriptor descriptor = new()
        {
            Issuer = "orbit-bff",
            Audience = "orbit-api",
            NotBefore = now.UtcDateTime,
            IssuedAt = now.UtcDateTime,
            Expires = now.AddMinutes(10).UtcDateTime,
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["sub"] = subjectId,
                ["subject_id"] = subjectId,
                ["user_id"] = subjectUserId.ToString("D"),
                ["actor_id"] = actorId,
                ["act"] = JsonSerializer.Serialize(new { sub = actorId }),
                ["jti"] = impersonationId.ToString("D"),
            },
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
