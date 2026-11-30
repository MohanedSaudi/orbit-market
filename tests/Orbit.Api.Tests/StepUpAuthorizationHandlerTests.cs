using System.Diagnostics.Metrics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.Api.Security;
using Orbit.BuildingBlocks.Application.Security;

namespace Orbit.Api.Tests;

public sealed class StepUpAuthorizationHandlerTests
{
    [Fact]
    public async Task PasswordOnlyAcr1_Returns401WithRfc9470ChallengeHeader_Not403()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using StepUpTestHost host = await StepUpTestHost.CreateAsync(now, ct);

        using HttpResponseMessage response = await host.SendAsync(
            "/api/v1/payments/payout-bank",
            subject: "kc-sub-1",
            acr: "1",
            authTime: now.AddSeconds(-30),
            roles: ["VendorOwner"],
            ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        AssertStepUpChallengeHeader(response, expectedAcr: 2, expectedMaxAge: 300);

        ProblemDetails? problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(ct);
        Assert.NotNull(problem);
        Assert.Equal(401, problem.Status);
        Assert.Equal("insufficient_user_authentication", problem.Extensions["error"]?.ToString());
        Assert.Equal("2", problem.Extensions["acr_values"]?.ToString());
        Assert.Equal("300", problem.Extensions["max_age"]?.ToString());
    }

    [Fact]
    public async Task StaleAuthTimeOlderThanMaxAge_Returns401WithRfc9470ChallengeHeader()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 10, 0, TimeSpan.Zero);
        await using StepUpTestHost host = await StepUpTestHost.CreateAsync(now, ct);

        // auth_time is 301 seconds ago (> 300s max_age) even though acr=2.
        using HttpResponseMessage response = await host.SendAsync(
            "/api/v1/payments/payout-bank",
            subject: "kc-sub-2",
            acr: "2",
            authTime: now.AddSeconds(-301),
            roles: ["VendorOwner"],
            ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        AssertStepUpChallengeHeader(response, expectedAcr: 2, expectedMaxAge: 300);
    }

    [Fact]
    public async Task MissingAcrOrAuthTimeClaims_Returns401WithRfc9470ChallengeHeader()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using StepUpTestHost host = await StepUpTestHost.CreateAsync(now, ct);

        using HttpResponseMessage missingAuthTime = await host.SendAsync(
            "/api/v1/payments/payout-bank",
            subject: "kc-sub-3",
            acr: "2",
            authTime: null,
            roles: ["VendorOwner"],
            ct);

        Assert.Equal(HttpStatusCode.Unauthorized, missingAuthTime.StatusCode);
        AssertStepUpChallengeHeader(missingAuthTime, expectedAcr: 2, expectedMaxAge: 300);

        using HttpResponseMessage nonNumericAcr = await host.SendAsync(
            "/api/v1/payments/payout-bank",
            subject: "kc-sub-3",
            acr: "urn:mace:incommon:iap:silver",
            authTime: now.AddSeconds(-10),
            roles: ["VendorOwner"],
            ct);

        Assert.Equal(HttpStatusCode.Unauthorized, nonNumericAcr.StatusCode);
        AssertStepUpChallengeHeader(nonNumericAcr, expectedAcr: 2, expectedMaxAge: 300);
    }

    [Fact]
    public async Task FreshMfaAcr2WithinMaxAge_SucceedsWith200()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using StepUpTestHost host = await StepUpTestHost.CreateAsync(now, ct);

        // Exact boundary (300 seconds old) is within max_age.
        using HttpResponseMessage boundaryResponse = await host.SendAsync(
            "/api/v1/payments/payout-bank",
            subject: "kc-sub-4",
            acr: "2",
            authTime: now.AddSeconds(-300),
            roles: ["VendorOwner"],
            ct);

        Assert.Equal(HttpStatusCode.OK, boundaryResponse.StatusCode);

        // Advance clock by 1 second -> same auth_time is now stale (301s) -> 401 step-up.
        host.Clock.Advance(TimeSpan.FromSeconds(1));

        using HttpResponseMessage expiredResponse = await host.SendAsync(
            "/api/v1/payments/payout-bank",
            subject: "kc-sub-4",
            acr: "2",
            authTime: now.AddSeconds(-300),
            roles: ["VendorOwner"],
            ct);

        Assert.Equal(HttpStatusCode.Unauthorized, expiredResponse.StatusCode);
        AssertStepUpChallengeHeader(expiredResponse, expectedAcr: 2, expectedMaxAge: 300);
    }

    [Fact]
    public async Task UnauthorizedRoleWithAcr1_Returns403Forbidden_WithoutLeakingStepUpChallenge()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using StepUpTestHost host = await StepUpTestHost.CreateAsync(now, ct);

        using HttpResponseMessage response = await host.SendAsync(
            "/api/v1/payments/payout-bank",
            subject: "kc-sub-buyer",
            acr: "1",
            authTime: now.AddSeconds(-10),
            roles: ["Buyer"],
            ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(response.Headers.Contains("WWW-Authenticate"));
    }

    [Fact]
    public async Task UnauthenticatedRequest_ReturnsStandard401_WithoutStepUpHint()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using StepUpTestHost host = await StepUpTestHost.CreateAsync(now, ct);

        using HttpResponseMessage response = await host.Client.GetAsync(
            new Uri("/api/v1/payments/payout-bank", UriKind.Relative),
            ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain(
            response.Headers.WwwAuthenticate.Select(static h => h.ToString()),
            static value => value.Contains("insufficient_user_authentication", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CustomStepUpParameters_AreReflectedInChallengeHeader()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await using StepUpTestHost host = await StepUpTestHost.CreateAsync(now, ct);
        using StepUpMetricCollector metrics = new();

        using HttpResponseMessage response = await host.SendAsync(
            "/api/v1/payments/payout-approve",
            subject: "kc-sub-fin",
            acr: "2",
            authTime: now.AddSeconds(-90),
            roles: ["Finance"],
            ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        AssertStepUpChallengeHeader(response, expectedAcr: 2, expectedMaxAge: 60);
        Assert.True(metrics.GetCount("orbit.auth.step_up") >= 1);
    }

    private static void AssertStepUpChallengeHeader(HttpResponseMessage response, int expectedAcr, int expectedMaxAge)
    {
        string expected =
            $"Bearer error=\"insufficient_user_authentication\", acr_values=\"{expectedAcr}\", max_age=\"{expectedMaxAge}\"";

        Assert.True(response.Headers.TryGetValues("WWW-Authenticate", out IEnumerable<string>? values));
        string header = Assert.Single(values);
        Assert.Equal(expected, header);
    }

    private sealed class StepUpTestHost : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private StepUpTestHost(WebApplication app, HttpClient client, ManualTimeProvider clock)
        {
            _app = app;
            Client = client;
            Clock = clock;
        }

        public HttpClient Client { get; }

        public ManualTimeProvider Clock { get; }

        public static async Task<StepUpTestHost> CreateAsync(DateTimeOffset initialUtc, CancellationToken ct)
        {
            ManualTimeProvider clock = new(initialUtc);

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Services.AddSingleton<TimeProvider>(clock);
            builder.Services.AddProblemDetails();

            builder.Services.AddAuthentication(StepUpStubAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, StepUpStubAuthHandler>(StepUpStubAuthHandler.SchemeName, _ => { });

            builder.Services.AddAuthorization(options =>
            {
                options.AddStepUpMfaPolicy();
                options.AddPolicy("VendorOwnerStepUp", policy => policy
                    .RequireRole("VendorOwner")
                    .RequireStepUpMfa(acr: 2, maxAgeSeconds: 300));
            });

            builder.Services.AddSingleton<IAuthorizationHandler, StepUpAuthorizationHandler>();
            builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, StepUpAuthorizationMiddlewareResultHandler>();

            WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();

            app.MapGet("/api/v1/payments/payout-bank", () => Results.Ok(new { ok = true }))
                .RequireAuthorization("VendorOwnerStepUp");

            app.MapGet("/api/v1/payments/payout-approve", () => Results.Ok(new { ok = true }))
                .RequireStepUpMfa(acr: 2, maxAgeSeconds: 60);

            await app.StartAsync(ct);
            return new StepUpTestHost(app, app.GetTestClient(), clock);
        }

        public Task<HttpResponseMessage> SendAsync(
            string path,
            string subject,
            string? acr,
            DateTimeOffset? authTime,
            string[] roles,
            CancellationToken ct)
        {
            HttpRequestMessage request = new(HttpMethod.Get, path);
            request.Headers.Add(StepUpStubAuthHandler.SubjectHeader, subject);
            if (acr is not null)
            {
                request.Headers.Add(StepUpStubAuthHandler.AcrHeader, acr);
            }

            if (authTime.HasValue)
            {
                request.Headers.Add(
                    StepUpStubAuthHandler.AuthTimeHeader,
                    authTime.Value.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
            }

            if (roles.Length > 0)
            {
                request.Headers.Add(StepUpStubAuthHandler.RolesHeader, string.Join(',', roles));
            }

            return Client.SendAsync(request, ct);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    private sealed class StepUpStubAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "StepUpStubAuth";
        public const string SubjectHeader = "X-Test-Sub";
        public const string AcrHeader = "X-Test-Acr";
        public const string AuthTimeHeader = "X-Test-AuthTime";
        public const string RolesHeader = "X-Test-Roles";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(SubjectHeader, out var sub) || string.IsNullOrWhiteSpace(sub.ToString()))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            List<Claim> claims = [new Claim("sub", sub.ToString())];
            if (Request.Headers.TryGetValue(AcrHeader, out var acr) && !string.IsNullOrWhiteSpace(acr.ToString()))
            {
                claims.Add(new Claim("acr", acr.ToString()));
            }

            if (Request.Headers.TryGetValue(AuthTimeHeader, out var authTime) && !string.IsNullOrWhiteSpace(authTime.ToString()))
            {
                claims.Add(new Claim("auth_time", authTime.ToString()));
            }

            if (Request.Headers.TryGetValue(RolesHeader, out var roles) && !string.IsNullOrWhiteSpace(roles.ToString()))
            {
                foreach (string role in roles.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    claims.Add(new Claim(ClaimTypes.Role, role));
                }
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

    private sealed class StepUpMetricCollector : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> _counts = new(StringComparer.Ordinal);

        public StepUpMetricCollector()
        {
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == StepUpTelemetry.MeterName)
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
