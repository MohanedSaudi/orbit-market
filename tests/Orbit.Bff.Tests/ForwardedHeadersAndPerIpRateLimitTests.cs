using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace Orbit.Bff.Tests;

public sealed class ForwardedHeadersAndPerIpRateLimitTests
{
    [Fact]
    public async Task OrbitBff_HonorsForwardedHeadersFromTrustedProxy_AndPartitionsRateLimitPerForwardedIp()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using BffTestHost baseHost = new();
        using Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host = baseHost.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ForwardedHeaders:KnownProxies:0"] = "10.0.0.10",
                    ["ForwardedHeaders:ForwardLimit"] = "1",
                    ["Bff:RateLimiting:Login:PermitLimit"] = "2",
                    ["Bff:RateLimiting:Login:WindowSeconds"] = "60",
                });
            });
        });

        // Client A exhausts 2 permits via X-Forwarded-For from trusted proxy.
        for (int i = 0; i < 2; i++)
        {
            HttpContext ok = await SendLoginAsync(host.Server, "10.0.0.10", "198.51.100.10", "https", ct);
            Assert.Equal(StatusCodes.Status302Found, ok.Response.StatusCode);
            Assert.Equal("https", ok.Request.Scheme);
            Assert.Equal("198.51.100.10", ok.Connection.RemoteIpAddress?.ToString());
        }

        HttpContext limited = await SendLoginAsync(host.Server, "10.0.0.10", "198.51.100.10", "https", ct);
        Assert.Equal(StatusCodes.Status429TooManyRequests, limited.Response.StatusCode);

        // Client B behind the same trusted proxy succeeds with its own IP bucket.
        HttpContext clientB = await SendLoginAsync(host.Server, "10.0.0.10", "198.51.100.20", "https", ct);
        Assert.Equal(StatusCodes.Status302Found, clientB.Response.StatusCode);
        Assert.Equal("198.51.100.20", clientB.Connection.RemoteIpAddress?.ToString());
    }

    [Fact]
    public async Task StartImpersonation_WhenAuditAppendFails_NotifiesDownstreamStopAndReturns503()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid buyerId = Guid.Parse("01960000-0000-7000-8000-000000000042");
        Guid actorId = Guid.Parse("01960000-0000-7000-8000-000000000007");
        Guid impersonationId = Guid.Parse("01960000-0000-7000-8000-000000000999");

        using BffTestHost host = new();
        host.DownstreamApi.CustomResponder = (req, _) =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/api/v1/identity/impersonation/start", StringComparison.OrdinalIgnoreCase))
            {
                DateTimeOffset now = host.Clock.GetUtcNow();
                string payload = JsonSerializer.Serialize(new
                {
                    impersonationId,
                    actorUserId = actorId,
                    actorSubjectId = "kc-support-1",
                    subjectUserId = buyerId,
                    subjectKeycloakId = "kc-buyer-42",
                    subjectEmail = "buyer@orbit.eg",
                    subjectDisplayName = "Cairo Buyer",
                    reason = "Ticket #5001",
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

        using HttpClient client = host.CreateBffClient();
        await host.SignInAsync(client, subject: "kc-support-1", roles: ["Support"]);

        host.DownstreamApi.Clear();
        host.AuditStream.NextException = new InvalidOperationException("Redis audit stream down");

        using HttpRequestMessage startReq = new(HttpMethod.Post, "/bff/impersonation/start")
        {
            Content = JsonContent.Create(new { targetUserId = buyerId, reason = "Ticket #5001" }),
        };
        startReq.Headers.Add("X-CSRF", "1");
        startReq.Headers.Add("Origin", BffTestHost.TrustedOrigin);

        using HttpResponseMessage response = await client.SendAsync(startReq, ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

        Assert.Contains(host.DownstreamApi.CapturedRequests, r =>
            r.Method == HttpMethod.Post &&
            r.RequestUri.AbsolutePath.EndsWith("/api/v1/identity/impersonation/stop", StringComparison.OrdinalIgnoreCase));
    }

    private static Task<HttpContext> SendLoginAsync(
        Microsoft.AspNetCore.TestHost.TestServer server,
        string remoteIp,
        string forwardedFor,
        string forwardedProto,
        CancellationToken ct) =>
        server.SendAsync(ctx =>
        {
            ctx.Connection.RemoteIpAddress = IPAddress.Parse(remoteIp);
            ctx.Request.Method = HttpMethods.Get;
            ctx.Request.Scheme = "http";
            ctx.Request.Host = new HostString("localhost");
            ctx.Request.Path = "/bff/login";
            ctx.Request.QueryString = new QueryString("?returnUrl=/account");
            ctx.Request.Headers["X-Forwarded-For"] = forwardedFor;
            ctx.Request.Headers["X-Forwarded-Proto"] = forwardedProto;
        }, ct);
}
