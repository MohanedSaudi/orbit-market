using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.JsonWebTokens;

using Orbit.Bff.Impersonation;

namespace Orbit.Bff.Tests;

public sealed class BffImpersonationTests
{
    private static readonly Guid BuyerUserId = Guid.Parse("01960000-0000-7000-8000-000000000042");
    private static readonly Guid ActorUserId = Guid.Parse("01960000-0000-7000-8000-000000000007");
    private static readonly Guid ImpersonationId = Guid.Parse("01960000-0000-7000-8000-000000000999");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task StartImpersonation_WithoutReason_Returns422AndDoesNotCallDownstreamApi(string? reason)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using BffTestHost host = new();
        using HttpClient client = host.CreateBffClient();

        await host.SignInAsync(client, subject: "kc-support-1", roles: ["Support"]);

        using HttpRequestMessage request = CreateCsrfJsonRequest(
            HttpMethod.Post,
            "/bff/impersonation/start",
            new { targetUserId = BuyerUserId, reason });

        using HttpResponseMessage response = await client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Empty(host.DownstreamApi.CapturedRequests);
        Assert.Empty(host.AuditStream.Entries);
    }

    [Fact]
    public async Task StartImpersonation_WithReason_ExposesDualIdentityClaims_LogsBothIdentities_AndBlocksSensitiveMutations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using BffTestHost host = new();
        ConfigureStartImpersonationResponder(host);
        using HttpClient client = host.CreateBffClient();

        await host.SignInAsync(client, subject: "kc-support-1", email: "agent@orbit.eg", roles: ["Support"]);

        // 1. Start impersonation with mandatory reason.
        using HttpRequestMessage startRequest = CreateCsrfJsonRequest(
            HttpMethod.Post,
            "/bff/impersonation/start",
            new { targetUserId = BuyerUserId, reason = "Ticket #4401: reproduce checkout promo error" });

        using HttpResponseMessage startResponse = await client.SendAsync(startRequest, ct);
        Assert.Equal(HttpStatusCode.OK, startResponse.StatusCode);

        // 2. GET /bff/user reflects dual identity (sub = buyer, actorId = agent, Buyer role only, no raw token).
        using HttpResponseMessage userResponse = await client.GetAsync(new Uri("/bff/user", UriKind.Relative), ct);
        Assert.Equal(HttpStatusCode.OK, userResponse.StatusCode);
        string userJson = await userResponse.Content.ReadAsStringAsync(ct);
        using JsonDocument userDoc = JsonDocument.Parse(userJson);
        Assert.Equal("kc-buyer-42", userDoc.RootElement.GetProperty("sub").GetString());
        Assert.Equal("kc-support-1", userDoc.RootElement.GetProperty("actorId").GetString());
        Assert.Equal("kc-buyer-42", userDoc.RootElement.GetProperty("subjectId").GetString());
        Assert.True(userDoc.RootElement.GetProperty("isImpersonating").GetBoolean());
        Assert.DoesNotContain("access_token", userJson, StringComparison.OrdinalIgnoreCase);

        // 3. Allowed proxied read request forwards signed time-boxed token & records actor_id + subject_id in audit stream & logs.
        host.DownstreamApi.Clear();
        using HttpResponseMessage ordersResponse = await client.GetAsync(
            new Uri("/bff/api/v1/ordering/orders", UriKind.Relative),
            ct);
        Assert.Equal(HttpStatusCode.OK, ordersResponse.StatusCode);

        CapturedDownstreamRequest proxied = Assert.Single(host.DownstreamApi.CapturedRequests);
        Assert.NotNull(proxied.Headers);
        Assert.True(proxied.Headers!.TryGetValue(ImpersonationConstants.TokenHeaderName, out string? rawImpToken));
        Assert.False(string.IsNullOrWhiteSpace(rawImpToken));

        JsonWebToken parsedToken = new JsonWebTokenHandler().ReadJsonWebToken(rawImpToken);
        Assert.Equal("kc-buyer-42", parsedToken.Subject);
        Assert.Equal("kc-support-1", parsedToken.GetClaim(ImpersonationConstants.ActorIdClaim).Value);
        Assert.Equal("kc-buyer-42", parsedToken.GetClaim(ImpersonationConstants.SubjectIdClaim).Value);
        Assert.Contains("kc-support-1", parsedToken.GetClaim(ImpersonationConstants.ActorClaim).Value, StringComparison.Ordinal);

        Assert.Contains(host.AuditStream.Entries, e =>
            e.EventType == "impersonation.request" &&
            e.ActorId == "kc-support-1" &&
            e.SubjectId == "kc-buyer-42" &&
            e.Path == "/bff/api/v1/ordering/orders" &&
            e.Outcome == "allowed");

        Assert.Contains(host.Logs.Entries, log =>
            log.Message.Contains("kc-support-1", StringComparison.Ordinal) &&
            log.Message.Contains("kc-buyer-42", StringComparison.Ordinal) &&
            log.Message.Contains("/bff/api/v1/ordering/orders", StringComparison.Ordinal) &&
            log.Properties.TryGetValue(ImpersonationConstants.ActorIdClaim, out string? actorProp) &&
            actorProp == "kc-support-1" &&
            log.Properties.TryGetValue(ImpersonationConstants.SubjectIdClaim, out string? subjectProp) &&
            subjectProp == "kc-buyer-42");

        // 4. Password, MFA, and Bank mutations are strictly blocked with 403 and never forwarded downstream.
        (HttpMethod Method, string Path, string Guardrail)[] blockedMutations =
        [
            (HttpMethod.Post, "/bff/api/v1/identity/account/change-password", "password"),
            (HttpMethod.Post, "/bff/api/v1/identity/mfa/totp/enroll", "mfa"),
            (HttpMethod.Put, $"/bff/api/v1/payments/vendors/{BuyerUserId:D}/bank-details", "bank"),
        ];

        foreach ((HttpMethod method, string path, string expectedGuardrail) in blockedMutations)
        {
            host.DownstreamApi.Clear();
            using HttpRequestMessage blockedReq = CreateCsrfJsonRequest(method, path, new { test = true });
            using HttpResponseMessage blockedResp = await client.SendAsync(blockedReq, ct);

            Assert.Equal(HttpStatusCode.Forbidden, blockedResp.StatusCode);
            Assert.Empty(host.DownstreamApi.CapturedRequests);

            ProblemDetails? problem = await blockedResp.Content.ReadFromJsonAsync<ProblemDetails>(ct);
            Assert.NotNull(problem);
            Assert.Equal(403, problem.Status);

            Assert.Contains(host.AuditStream.Entries, e =>
                e.EventType == "impersonation.mutation_blocked" &&
                e.ActorId == "kc-support-1" &&
                e.SubjectId == "kc-buyer-42" &&
                e.Path == path &&
                e.StatusCode == 403 &&
                e.Detail == expectedGuardrail);
        }
    }

    [Fact]
    public async Task Impersonation_WhenTimeBoxExpires_RejectsWith401AndAuditsExpiry()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using BffTestHost host = new();
        ConfigureStartImpersonationResponder(host);
        using HttpClient client = host.CreateBffClient();

        await host.SignInAsync(client, subject: "kc-support-1", roles: ["Support"]);

        using HttpRequestMessage startRequest = CreateCsrfJsonRequest(
            HttpMethod.Post,
            "/bff/impersonation/start",
            new { targetUserId = BuyerUserId, reason = "Ticket #4402" });
        using HttpResponseMessage startResponse = await client.SendAsync(startRequest, ct);
        Assert.Equal(HttpStatusCode.OK, startResponse.StatusCode);

        // Advance past the 15-minute time-box.
        host.Clock.Advance(TimeSpan.FromMinutes(16));
        host.DownstreamApi.Clear();

        using HttpResponseMessage expiredResponse = await client.GetAsync(
            new Uri("/bff/api/v1/ordering/orders", UriKind.Relative),
            ct);

        Assert.Equal(HttpStatusCode.Unauthorized, expiredResponse.StatusCode);
        Assert.Empty(host.DownstreamApi.CapturedRequests);
        Assert.Contains(host.AuditStream.Entries, e =>
            e.EventType == "impersonation.expired" &&
            e.ActorId == "kc-support-1" &&
            e.SubjectId == "kc-buyer-42");
    }

    [Fact]
    public async Task ProxiedRequest_StripsSpoofedClientImpersonationHeader_WhenNotImpersonating()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using BffTestHost host = new();
        using HttpClient client = host.CreateBffClient();

        await host.SignInAsync(client, subject: "kc-buyer-normal", roles: ["Buyer"]);

        using HttpRequestMessage spoofed = new(HttpMethod.Get, "/bff/api/v1/ordering/orders");
        spoofed.Headers.Add(ImpersonationConstants.TokenHeaderName, "forged.jwt.token");

        using HttpResponseMessage response = await client.SendAsync(spoofed, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        CapturedDownstreamRequest proxied = Assert.Single(host.DownstreamApi.CapturedRequests);
        Assert.False(proxied.Headers!.ContainsKey(ImpersonationConstants.TokenHeaderName));
    }

    [Fact]
    public async Task ImpersonatedRequest_WhenAuditStreamFails_FailsClosedWith503WithoutProxying()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using BffTestHost host = new();
        ConfigureStartImpersonationResponder(host);
        using HttpClient client = host.CreateBffClient();

        await host.SignInAsync(client, subject: "kc-support-1", roles: ["Support"]);

        using HttpRequestMessage startRequest = CreateCsrfJsonRequest(
            HttpMethod.Post,
            "/bff/impersonation/start",
            new { targetUserId = BuyerUserId, reason = "Ticket #4403" });
        using HttpResponseMessage startResponse = await client.SendAsync(startRequest, ct);
        Assert.Equal(HttpStatusCode.OK, startResponse.StatusCode);

        host.DownstreamApi.Clear();
        host.AuditStream.NextException = new InvalidOperationException("Audit Redis stream unavailable");

        using HttpResponseMessage response = await client.GetAsync(
            new Uri("/bff/api/v1/ordering/orders", UriKind.Relative),
            ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Empty(host.DownstreamApi.CapturedRequests);
    }

    [Fact]
    public async Task StopImpersonation_RestoresSupportAgentSessionAndAuditsEnd()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using BffTestHost host = new();
        ConfigureStartImpersonationResponder(host);
        using HttpClient client = host.CreateBffClient();

        await host.SignInAsync(client, subject: "kc-support-1", roles: ["Support"]);

        using HttpRequestMessage startRequest = CreateCsrfJsonRequest(
            HttpMethod.Post,
            "/bff/impersonation/start",
            new { targetUserId = BuyerUserId, reason = "Ticket #4404" });
        using HttpResponseMessage startResponse = await client.SendAsync(startRequest, ct);
        Assert.Equal(HttpStatusCode.OK, startResponse.StatusCode);

        using HttpRequestMessage stopRequest = CreateCsrfJsonRequest(
            HttpMethod.Post,
            "/bff/impersonation/stop",
            new { endReason = "Done investigating" });
        using HttpResponseMessage stopResponse = await client.SendAsync(stopRequest, ct);
        Assert.Equal(HttpStatusCode.NoContent, stopResponse.StatusCode);

        using HttpResponseMessage userResponse = await client.GetAsync(new Uri("/bff/user", UriKind.Relative), ct);
        Assert.Equal(HttpStatusCode.OK, userResponse.StatusCode);
        using JsonDocument userDoc = JsonDocument.Parse(await userResponse.Content.ReadAsStringAsync(ct));
        Assert.Equal("kc-support-1", userDoc.RootElement.GetProperty("sub").GetString());
        Assert.False(userDoc.RootElement.GetProperty("isImpersonating").GetBoolean());

        Assert.Contains(host.AuditStream.Entries, e =>
            e.EventType == "impersonation.ended" &&
            e.ActorId == "kc-support-1" &&
            e.SubjectId == "kc-buyer-42");
    }

    private static void ConfigureStartImpersonationResponder(BffTestHost host)
    {
        host.DownstreamApi.CustomResponder = (req, _) =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/api/v1/identity/impersonation/start", StringComparison.OrdinalIgnoreCase))
            {
                DateTimeOffset now = host.Clock.GetUtcNow();
                string payload = JsonSerializer.Serialize(new
                {
                    impersonationId = ImpersonationId,
                    actorUserId = ActorUserId,
                    actorSubjectId = "kc-support-1",
                    subjectUserId = BuyerUserId,
                    subjectKeycloakId = "kc-buyer-42",
                    subjectEmail = "buyer@orbit.eg",
                    subjectDisplayName = "Cairo Buyer",
                    reason = "Ticket #4401: reproduce checkout promo error",
                    startedAt = now,
                    expiresAt = now.AddMinutes(15),
                });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json"),
                };
            }

            if (req.RequestUri.AbsolutePath.EndsWith("/api/v1/identity/impersonation/stop", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return null;
        };
    }

    private static HttpRequestMessage CreateCsrfJsonRequest(HttpMethod method, string path, object body)
    {
        HttpRequestMessage request = new(method, path)
        {
            Content = JsonContent.Create(body, options: new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        };
        request.Headers.Add("X-CSRF", "1");
        request.Headers.Add("Origin", BffTestHost.TrustedOrigin);
        return request;
    }
}
