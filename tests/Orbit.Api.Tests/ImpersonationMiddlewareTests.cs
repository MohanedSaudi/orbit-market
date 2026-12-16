using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using Orbit.Api.Middleware;

namespace Orbit.Api.Tests;

public sealed class ImpersonationMiddlewareTests
{
    private const string SigningSecret = "orbit-api-impersonation-hmac-test-secret-2026!";

    [Fact]
    public async Task ValidImpersonationToken_ProjectsDualIdentityPrincipal_LogsBothIds_AndBlocksSensitiveMutations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 16, 14, 0, 0, TimeSpan.Zero);
        await using ApiImpersonationTestHost host = await ApiImpersonationTestHost.CreateAsync(now, SigningSecret, ct);

        string token = CreateSignedToken(
            actorId: "kc-support-1",
            subjectId: "kc-buyer-99",
            subjectUserId: Guid.Parse("01960000-0000-7000-8000-000000000099"),
            impersonationId: Guid.CreateVersion7(now),
            issuedAt: now,
            expiresAt: now.AddMinutes(15),
            signingSecret: SigningSecret);

        // Allowed read resolves buyer identity with dual-identity claims and Buyer role only.
        using HttpRequestMessage readReq = new(HttpMethod.Get, "/api/v1/test/whoami");
        readReq.Headers.Add(StubBearerAuthHandler.SubjectHeader, "kc-support-1");
        readReq.Headers.Add(StubBearerAuthHandler.RoleHeader, "Support");
        readReq.Headers.Add(ImpersonationMiddlewareDefaults.TokenHeaderName, token);

        using HttpResponseMessage readResp = await host.Client.SendAsync(readReq, ct);
        Assert.Equal(HttpStatusCode.OK, readResp.StatusCode);

        using JsonDocument doc = JsonDocument.Parse(await readResp.Content.ReadAsStringAsync(ct));
        Assert.Equal("kc-buyer-99", doc.RootElement.GetProperty("sub").GetString());
        Assert.Equal("kc-support-1", doc.RootElement.GetProperty("actorId").GetString());
        Assert.Equal("kc-buyer-99", doc.RootElement.GetProperty("subjectId").GetString());
        Assert.True(doc.RootElement.GetProperty("isBuyer").GetBoolean());
        Assert.False(doc.RootElement.GetProperty("isAdmin").GetBoolean());

        Assert.Contains(host.Logs.Entries, entry =>
            entry.Contains("kc-support-1", StringComparison.Ordinal) &&
            entry.Contains("kc-buyer-99", StringComparison.Ordinal));

        // Bank mutation blocked with 403 at API layer too.
        using HttpRequestMessage bankReq = new(HttpMethod.Put, "/api/v1/payments/vendors/01960000-0000-7000-8000-000000000099/bank-details");
        bankReq.Headers.Add(StubBearerAuthHandler.SubjectHeader, "kc-support-1");
        bankReq.Headers.Add(StubBearerAuthHandler.RoleHeader, "Support");
        bankReq.Headers.Add(ImpersonationMiddlewareDefaults.TokenHeaderName, token);

        using HttpResponseMessage bankResp = await host.Client.SendAsync(bankReq, ct);
        Assert.Equal(HttpStatusCode.Forbidden, bankResp.StatusCode);
    }

    [Fact]
    public async Task ExpiredOrActorMismatchedToken_IsRejectedWith401()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 16, 14, 0, 0, TimeSpan.Zero);
        await using ApiImpersonationTestHost host = await ApiImpersonationTestHost.CreateAsync(now, SigningSecret, ct);

        string validToken = CreateSignedToken(
            actorId: "kc-support-1",
            subjectId: "kc-buyer-99",
            subjectUserId: Guid.CreateVersion7(now),
            impersonationId: Guid.CreateVersion7(now),
            issuedAt: now,
            expiresAt: now.AddMinutes(10),
            signingSecret: SigningSecret);

        // Mismatched bearer actor -> 401.
        using HttpRequestMessage mismatchReq = new(HttpMethod.Get, "/api/v1/test/whoami");
        mismatchReq.Headers.Add(StubBearerAuthHandler.SubjectHeader, "kc-other-user");
        mismatchReq.Headers.Add(ImpersonationMiddlewareDefaults.TokenHeaderName, validToken);

        using HttpResponseMessage mismatchResp = await host.Client.SendAsync(mismatchReq, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, mismatchResp.StatusCode);

        // Expired token -> 401.
        host.Clock.Advance(TimeSpan.FromMinutes(11));
        using HttpRequestMessage expiredReq = new(HttpMethod.Get, "/api/v1/test/whoami");
        expiredReq.Headers.Add(StubBearerAuthHandler.SubjectHeader, "kc-support-1");
        expiredReq.Headers.Add(ImpersonationMiddlewareDefaults.TokenHeaderName, validToken);

        using HttpResponseMessage expiredResp = await host.Client.SendAsync(expiredReq, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, expiredResp.StatusCode);
    }

    private static string CreateSignedToken(
        string actorId,
        string subjectId,
        Guid subjectUserId,
        Guid impersonationId,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        string signingSecret)
    {
        SymmetricSecurityKey key = new(Encoding.UTF8.GetBytes(signingSecret));
        SigningCredentials credentials = new(key, SecurityAlgorithms.HmacSha256);
        SecurityTokenDescriptor descriptor = new()
        {
            Issuer = ImpersonationMiddlewareDefaults.Issuer,
            Audience = ImpersonationMiddlewareDefaults.Audience,
            NotBefore = issuedAt.UtcDateTime,
            IssuedAt = issuedAt.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = credentials,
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

    private sealed class ApiImpersonationTestHost : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private ApiImpersonationTestHost(WebApplication app, HttpClient client, ManualClock clock, CapturingLoggerProvider logs)
        {
            _app = app;
            Client = client;
            Clock = clock;
            Logs = logs;
        }

        public HttpClient Client { get; }

        public ManualClock Clock { get; }

        public CapturingLoggerProvider Logs { get; }

        public static async Task<ApiImpersonationTestHost> CreateAsync(DateTimeOffset now, string secret, CancellationToken ct)
        {
            ManualClock clock = new(now);
            CapturingLoggerProvider logs = new();

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Logging.AddProvider(logs);
            builder.Services.AddSingleton<TimeProvider>(clock);
            builder.Services.Configure<ApiImpersonationOptions>(options => options.SigningSecret = secret);
            builder.Services.AddSingleton<ImpersonationMiddleware>();
            builder.Services.AddAuthentication(StubBearerAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, StubBearerAuthHandler>(StubBearerAuthHandler.SchemeName, _ => { });
            builder.Services.AddAuthorization();

            WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseMiddleware<ImpersonationMiddleware>();
            app.UseAuthorization();

            app.MapGet("/api/v1/test/whoami", (ClaimsPrincipal user) => Results.Ok(new
            {
                sub = user.FindFirst("sub")?.Value,
                actorId = user.FindFirst("actor_id")?.Value,
                subjectId = user.FindFirst("subject_id")?.Value,
                isBuyer = user.IsInRole("Buyer"),
                isAdmin = user.IsInRole("Admin") || user.IsInRole("Support"),
            })).RequireAuthorization();

            app.MapPut("/api/v1/payments/vendors/{storeId:guid}/bank-details", () => Results.Ok()).RequireAuthorization();

            await app.StartAsync(ct);
            return new ApiImpersonationTestHost(app, app.GetTestClient(), clock, logs);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    private sealed class ManualClock(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _now = initialUtc;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }

    private sealed class StubBearerAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "StubBearer";
        public const string SubjectHeader = "X-Test-Sub";
        public const string RoleHeader = "X-Test-Role";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(SubjectHeader, out var sub) || string.IsNullOrWhiteSpace(sub.ToString()))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            List<Claim> claims = [new Claim("sub", sub.ToString())];
            if (Request.Headers.TryGetValue(RoleHeader, out var role) && !string.IsNullOrWhiteSpace(role.ToString()))
            {
                claims.Add(new Claim(ClaimTypes.Role, role.ToString()));
            }

            ClaimsIdentity identity = new(claims, SchemeName);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
        }
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _entries = new();

        public IReadOnlyList<string> Entries => [.. _entries];

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(_entries);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(ConcurrentQueue<string> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                entries.Enqueue(formatter(state, exception));
            }
        }
    }
}
