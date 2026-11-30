using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.Api.Middleware;
using Orbit.BuildingBlocks.Presentation.Security;

using StackExchange.Redis;

namespace Orbit.Api.Tests;

public sealed class SessionRevocationMiddlewareTests
{
    [Fact]
    public async Task RevokedSid_RejectsWithinTwoSeconds_AfterLocalCacheExpires()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using MiddlewareTestHost host = await MiddlewareTestHost.CreateAsync(now, ct);

        // First request: session active -> 200 OK, caches state locally for 1.5 s.
        using HttpResponseMessage initial = await host.SendAuthenticatedAsync("/api/v1/orders", "kc-sub-1", "sid-1", now, ct);
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
        Assert.Equal(1, host.Store.CallCount);

        // Revoke sid in Redis while local cache (< 1.5 s) is still warm.
        host.Store.RevokeSid("sid-1");
        host.Clock.Advance(TimeSpan.FromSeconds(1));

        using HttpResponseMessage withinCache = await host.SendAuthenticatedAsync("/api/v1/orders", "kc-sub-1", "sid-1", now, ct);
        Assert.Equal(HttpStatusCode.OK, withinCache.StatusCode);
        Assert.Equal(1, host.Store.CallCount);

        // Advance past 1.5 s cache TTL (still < 2 s total elapsed since revocation) -> rejected with 401.
        host.Clock.Advance(TimeSpan.FromMilliseconds(600));

        using HttpResponseMessage afterCacheExpiry = await host.SendAuthenticatedAsync("/api/v1/orders", "kc-sub-1", "sid-1", now, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, afterCacheExpiry.StatusCode);
        Assert.Equal(2, host.Store.CallCount);

        ProblemDetails? problem = await afterCacheExpiry.Content.ReadFromJsonAsync<ProblemDetails>(ct);
        Assert.NotNull(problem);
        Assert.Equal(401, problem.Status);
    }

    [Fact]
    public async Task NotBefore_RejectsTokenIssuedBeforeTimestamp_AllowsTokenIssuedAtOrAfter()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset issuedOld = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset notBefore = issuedOld.AddSeconds(30);
        DateTimeOffset issuedNew = notBefore;

        await using MiddlewareTestHost host = await MiddlewareTestHost.CreateAsync(notBefore.AddSeconds(5), ct);
        host.Store.SetNotBefore("kc-sub-nbf", notBefore);

        using HttpResponseMessage staleResponse = await host.SendAuthenticatedAsync("/api/v1/orders", "kc-sub-nbf", "sid-old", issuedOld, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, staleResponse.StatusCode);

        using HttpResponseMessage freshResponse = await host.SendAuthenticatedAsync("/api/v1/orders", "kc-sub-nbf", "sid-new", issuedNew, ct);
        Assert.Equal(HttpStatusCode.OK, freshResponse.StatusCode);
    }

    [Fact]
    public async Task RedisOutage_FailsClosedWith503OnPaymentRoutes_AndFailsOpenWithAlertMetricOnReadRoutes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using MiddlewareTestHost host = await MiddlewareTestHost.CreateAsync(now, ct);
        using MetricCollector metrics = new();

        host.Store.NextException = new RedisException("Redis down");

        // Payment route marked with [FailClosedOnRevocationStoreFailure] -> 503 + fail_closed metric.
        using HttpResponseMessage paymentResponse = await host.SendAuthenticatedAsync("/api/v1/payments/authorize", "kc-sub-pay", "sid-pay", now, ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, paymentResponse.StatusCode);

        ProblemDetails? problem = await paymentResponse.Content.ReadFromJsonAsync<ProblemDetails>(ct);
        Assert.NotNull(problem);
        Assert.Equal(503, problem.Status);
        Assert.Equal(1, metrics.GetCount(SessionRevocationTelemetry.RedisFailClosedCounterName));

        // Non-sensitive read route -> fails open (200) + increments alert metric.
        using HttpResponseMessage readResponse = await host.SendAuthenticatedAsync("/api/v1/catalog/products", "kc-sub-pay", "sid-pay", now, ct);
        Assert.Equal(HttpStatusCode.OK, readResponse.StatusCode);
        Assert.Equal(1, metrics.GetCount(SessionRevocationTelemetry.RedisFailOpenCounterName));

        // Failure was NOT cached; once Redis recovers, payment route succeeds immediately.
        host.Store.NextException = null;
        using HttpResponseMessage recoveredResponse = await host.SendAuthenticatedAsync("/api/v1/payments/authorize", "kc-sub-pay", "sid-pay", now, ct);
        Assert.Equal(HttpStatusCode.OK, recoveredResponse.StatusCode);
    }

    [Fact]
    public async Task UnauthenticatedRequest_SkipsRevocationStore_EvenOnFailClosedRoute()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using MiddlewareTestHost host = await MiddlewareTestHost.CreateAsync(now, ct);
        host.Store.NextException = new RedisException("Redis down");

        using HttpResponseMessage response = await host.Client.GetAsync(new Uri("/api/v1/payments/authorize", UriKind.Relative), ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, host.Store.CallCount);
    }

    [Fact]
    public async Task Logs_NeverContainRawAuthorizationToken()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using MiddlewareTestHost host = await MiddlewareTestHost.CreateAsync(now, ct);
        host.Store.RevokeSid("sid-log-check");

        const string secretJwt = "Bearer eyJhbGciOiJSUzI1NiJ9.super-secret-payload.signature";
        using HttpRequestMessage request = new(HttpMethod.Get, "/api/v1/orders");
        request.Headers.Add("Authorization", secretJwt);
        request.Headers.Add(StubHeaderAuthHandler.SubjectHeader, "kc-sub-log");
        request.Headers.Add(StubHeaderAuthHandler.SidHeader, "sid-log-check");
        request.Headers.Add(StubHeaderAuthHandler.IatHeader, now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        Assert.All(host.Logs.Entries, entry =>
        {
            Assert.DoesNotContain("super-secret-payload", entry, StringComparison.Ordinal);
            Assert.DoesNotContain("eyJhbGciOiJSUzI1NiJ9", entry, StringComparison.Ordinal);
        });
    }

    private sealed class MiddlewareTestHost : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private MiddlewareTestHost(
            WebApplication app,
            HttpClient client,
            ManualTimeProvider clock,
            StubRevocationCheckStore store,
            CapturingLoggerProvider logs)
        {
            _app = app;
            Client = client;
            Clock = clock;
            Store = store;
            Logs = logs;
        }

        public HttpClient Client { get; }

        public ManualTimeProvider Clock { get; }

        public StubRevocationCheckStore Store { get; }

        public CapturingLoggerProvider Logs { get; }

        public static async Task<MiddlewareTestHost> CreateAsync(DateTimeOffset initialUtc, CancellationToken ct)
        {
            ManualTimeProvider clock = new(initialUtc);
            StubRevocationCheckStore store = new();
            CapturingLoggerProvider logs = new();

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Logging.ClearProviders();
            builder.Logging.AddProvider(logs);

            builder.Services.AddSingleton<TimeProvider>(clock);
            builder.Services.AddSingleton<IRevocationCheckStore>(store);
            builder.Services.AddSingleton<SessionRevocationMiddleware>();
            builder.Services.Configure<SessionRevocationMiddlewareOptions>(o =>
                o.LocalCacheTtl = TimeSpan.FromMilliseconds(1500));

            builder.Services.AddAuthentication(StubHeaderAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, StubHeaderAuthHandler>(StubHeaderAuthHandler.SchemeName, _ => { });
            builder.Services.AddAuthorization();

            WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseMiddleware<SessionRevocationMiddleware>();
            app.UseAuthorization();

            app.MapGet("/api/v1/orders", () => Results.Ok(new { ok = true }))
                .RequireAuthorization();

            app.MapGet("/api/v1/catalog/products", () => Results.Ok(new { ok = true }))
                .RequireAuthorization();

            app.MapGet("/api/v1/payments/authorize", [FailClosedOnRevocationStoreFailure] () => Results.Ok(new { ok = true }))
                .RequireAuthorization();

            await app.StartAsync(ct);

            return new MiddlewareTestHost(app, app.GetTestClient(), clock, store, logs);
        }

        public Task<HttpResponseMessage> SendAuthenticatedAsync(
            string path,
            string subject,
            string sid,
            DateTimeOffset issuedAt,
            CancellationToken ct)
        {
            HttpRequestMessage request = new(HttpMethod.Get, path);
            request.Headers.Add(StubHeaderAuthHandler.SubjectHeader, subject);
            request.Headers.Add(StubHeaderAuthHandler.SidHeader, sid);
            request.Headers.Add(StubHeaderAuthHandler.IatHeader, issuedAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
            return Client.SendAsync(request, ct);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    private sealed class StubRevocationCheckStore : IRevocationCheckStore
    {
        private readonly ConcurrentDictionary<string, bool> _revokedSids = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, DateTimeOffset> _notBefore = new(StringComparer.Ordinal);
        private int _callCount;

        public int CallCount => Volatile.Read(ref _callCount);

        public Exception? NextException { get; set; }

        public void RevokeSid(string sid) => _revokedSids[sid] = true;

        public void SetNotBefore(string subject, DateTimeOffset nbfUtc) => _notBefore[subject] = nbfUtc;

        public Task<RevocationCheckResult> CheckAsync(
            string? keycloakSessionId,
            string? keycloakSubjectId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _callCount);

            if (NextException is { } ex)
            {
                return Task.FromException<RevocationCheckResult>(ex);
            }

            bool sidRevoked = !string.IsNullOrWhiteSpace(keycloakSessionId) && _revokedSids.ContainsKey(keycloakSessionId);
            DateTimeOffset? nbf = !string.IsNullOrWhiteSpace(keycloakSubjectId) && _notBefore.TryGetValue(keycloakSubjectId, out DateTimeOffset val)
                ? val
                : null;

            return Task.FromResult(new RevocationCheckResult(sidRevoked, nbf));
        }
    }

    private sealed class StubHeaderAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "StubAuth";
        public const string SubjectHeader = "X-Test-Sub";
        public const string SidHeader = "X-Test-Sid";
        public const string IatHeader = "X-Test-Iat";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(SubjectHeader, out var sub) || string.IsNullOrWhiteSpace(sub.ToString()))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            List<Claim> claims = [new Claim("sub", sub.ToString())];
            if (Request.Headers.TryGetValue(SidHeader, out var sid) && !string.IsNullOrWhiteSpace(sid.ToString()))
            {
                claims.Add(new Claim("sid", sid.ToString()));
            }

            if (Request.Headers.TryGetValue(IatHeader, out var iat) && !string.IsNullOrWhiteSpace(iat.ToString()))
            {
                claims.Add(new Claim("iat", iat.ToString()));
            }

            ClaimsIdentity identity = new(claims, SchemeName);
            AuthenticationTicket ticket = new(new ClaimsPrincipal(identity), SchemeName);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }

    private sealed class ManualTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(Entries);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(ConcurrentQueue<string> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                entries.Enqueue(formatter(state, exception));
            }
        }
    }

    private sealed class MetricCollector : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly ConcurrentDictionary<string, long> _counts = new(StringComparer.Ordinal);

        public MetricCollector()
        {
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == SessionRevocationTelemetry.MeterName)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };

            _listener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
            {
                _counts.AddOrUpdate(instrument.Name, measurement, (_, existing) => existing + measurement);
            });

            _listener.Start();
        }

        public long GetCount(string instrumentName) => _counts.GetValueOrDefault(instrumentName, 0);

        public void Dispose() => _listener.Dispose();
    }
}
