extern alias OrbitApi;
extern alias OrbitBff;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;

using Dapper;

using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Orbit.BuildingBlocks.Application.Security;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.BuildingBlocks.Presentation.Security;
using Orbit.Modules.Identity.Infrastructure;
using Orbit.Worker.Outbox;

using RabbitMQ.Client;
using RabbitMQ.Client.Events;

using StackExchange.Redis;

using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using Testcontainers.Redis;

using Yarp.ReverseProxy.Forwarder;

namespace Orbit.Modules.Identity.IntegrationTests.Fixtures;

public sealed record ObservedRabbitMqEvent(
    string RoutingKey,
    string EventType,
    Guid EventId,
    string AggregateId,
    string PayloadJson,
    string RawEnvelopeJson);

public sealed record KeycloakTokenSet(
    string AccessToken,
    string RefreshToken,
    string? IdToken,
    string SubjectId,
    string SessionId,
    string? Acr,
    long? AuthTime,
    long IssuedAt);

public sealed record BffSignInResult(
    string SessionKey,
    string[] SetCookieHeaders,
    string AccessToken,
    string RefreshToken,
    string SubjectId,
    string SessionId);

public sealed record SeededUser(
    Guid ProfileId,
    string KeycloakSubjectId,
    string Email,
    string Password);

public sealed partial class IdentityTestFixture : IAsyncLifetime
{
    public const string RealmName = "orbit";
    public const string BffClientId = "orbit-bff";
    public const string BffClientSecret = "orbit-bff-integration-secret";
    public const string AdminServiceClientId = "orbit-identity-admin";
    public const string AdminServiceClientSecret = "orbit-identity-admin-integration-secret";
    public const string WebhookSigningSecret = "orbit-identity-webhook-integration-secret-2026";
    public const string ImpersonationSigningSecret = "orbit-integration-impersonation-hmac-secret-2026!";
    public const string BffOrigin = "https://localhost:5001";
    public const string BffRedirectUri = $"{BffOrigin}/signin-oidc";
    public const string ApiInternalBaseAddress = "https://orbit-api.internal";
    public const string TestStepUpPath = "/__test/step-up";
    public const string TestPaymentFailClosedPath = "/__test/payments/fail-closed";

    private const string BootstrapAdminUser = "admin";
    private const string BootstrapAdminPassword = "admin";
    private const string ObserverQueueName = "identity-integration-tests.observer";

    private readonly PostgreSqlContainer _postgres;
    private readonly RabbitMqContainer _rabbitMq;
    private readonly RedisContainer _redis;
    private readonly IContainer _keycloak;

    private RabbitMqConnectionProvider? _rabbitConnectionProvider;
    private RabbitMqEventPublisher? _rabbitEventPublisher;
    private OutboxBatchProcessor? _outboxBatchProcessor;
    private IChannel? _observerChannel;
    private NpgsqlDataSource? _dataSource;
    private ConnectionMultiplexer? _redisMultiplexer;
    private readonly ConcurrentQueue<ObservedRabbitMqEvent> _observedEvents = new();

    public IdentityTestFixture()
    {
        _postgres = new PostgreSqlBuilder("postgres:18-alpine")
            .WithDatabase("orbit_identity_test")
            .WithUsername("orbit_admin")
            .WithPassword("orbit_admin_pass")
            .Build();

        _rabbitMq = new RabbitMqBuilder("rabbitmq:4.0-alpine")
            .WithUsername("orbit")
            .WithPassword("orbit_test_pass")
            .Build();

        _redis = new RedisBuilder("redis:7.4-alpine")
            .Build();

        string realmFilePath = FindRealmFilePath();
        _keycloak = new ContainerBuilder("quay.io/keycloak/keycloak:26.0")
            .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", BootstrapAdminUser)
            .WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", BootstrapAdminPassword)
            .WithEnvironment("ORBIT_BFF_CLIENT_SECRET", BffClientSecret)
            .WithPortBinding(8080, assignRandomHostPort: true)
            .WithBindMount(realmFilePath, "/opt/keycloak/data/import/orbit-realm.json", AccessMode.ReadOnly)
            .WithCommand("start-dev", "--import-realm")
            .WithWaitStrategy(Wait.ForUnixContainer()
                .UntilHttpRequestIsSucceeded(req => req
                    .ForPort(8080)
                    .ForPath($"/realms/{RealmName}/.well-known/openid-configuration")))
            .Build();
    }

    public string PostgresConnectionString => _postgres.GetConnectionString();

    public string RabbitMqConnectionString => _rabbitMq.GetConnectionString();

    public string RedisConnectionString => _redis.GetConnectionString();

    public string KeycloakBaseUrl { get; private set; } = string.Empty;

    public string ResolvedBffClientSecret { get; private set; } = BffClientSecret;

    public TimeSpan KeycloakStartupDuration { get; private set; }

    public OrbitApiWebApplicationFactory ApiFactory { get; private set; } = null!;

    public OrbitBffWebApplicationFactory BffFactory { get; private set; } = null!;

    public IConnectionMultiplexer Redis => _redisMultiplexer!;

    public async ValueTask InitializeAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Stopwatch keycloakWatch = Stopwatch.StartNew();

        Task keycloakTask = _keycloak.StartAsync(ct).ContinueWith(_ => keycloakWatch.Stop(), TaskScheduler.Default);
        await Task.WhenAll(
            _postgres.StartAsync(ct),
            _rabbitMq.StartAsync(ct),
            _redis.StartAsync(ct),
            keycloakTask).ConfigureAwait(false);

        KeycloakStartupDuration = keycloakWatch.Elapsed;
        int kcPort = _keycloak.GetMappedPublicPort(8080);
        KeycloakBaseUrl = $"http://{_keycloak.Hostname}:{kcPort}";

        await ProvisionKeycloakAdminServiceClientAsync(ct).ConfigureAwait(false);

        _dataSource = NpgsqlDataSource.Create(PostgresConnectionString);
        _redisMultiplexer = await ConnectionMultiplexer.ConnectAsync(RedisConnectionString).ConfigureAwait(false);

        ApiFactory = new OrbitApiWebApplicationFactory(
            PostgresConnectionString,
            RedisConnectionString,
            KeycloakBaseUrl,
            AdminServiceClientId,
            AdminServiceClientSecret,
            WebhookSigningSecret);

        // Force host boot and run EF Core migrations for the identity schema.
        _ = ApiFactory.Server;
        await MigrateIdentitySchemaAsync(ct).ConfigureAwait(false);

        BffFactory = new OrbitBffWebApplicationFactory(
            RedisConnectionString,
            KeycloakBaseUrl,
            BffClientId,
            ResolvedBffClientSecret,
            WebhookSigningSecret,
            ApiFactory.Server);
        _ = BffFactory.Server;

        await InitializeRabbitMqObserverAsync(ct).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_observerChannel is not null)
        {
            await _observerChannel.DisposeAsync().ConfigureAwait(false);
        }

        if (_rabbitEventPublisher is not null)
        {
            await _rabbitEventPublisher.DisposeAsync().ConfigureAwait(false);
        }

        if (_rabbitConnectionProvider is not null)
        {
            await _rabbitConnectionProvider.DisposeAsync().ConfigureAwait(false);
        }

        if (BffFactory is not null)
        {
            await BffFactory.DisposeAsync().ConfigureAwait(false);
        }

        if (ApiFactory is not null)
        {
            await ApiFactory.DisposeAsync().ConfigureAwait(false);
        }

        if (_redisMultiplexer is not null)
        {
            await _redisMultiplexer.DisposeAsync().ConfigureAwait(false);
        }

        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync().ConfigureAwait(false);
        }

        await Task.WhenAll(
            _keycloak.DisposeAsync().AsTask(),
            _redis.DisposeAsync().AsTask(),
            _rabbitMq.DisposeAsync().AsTask(),
            _postgres.DisposeAsync().AsTask()).ConfigureAwait(false);
    }

    public HttpClient CreateApiClient() => ApiFactory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri(ApiInternalBaseAddress),
        AllowAutoRedirect = false,
    });

    public HttpClient CreateBffClient(bool handleCookies = true) => BffFactory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri(BffOrigin),
        AllowAutoRedirect = false,
        HandleCookies = handleCookies,
    });

    public OrbitApiWebApplicationFactory CreateIsolatedApiFactory(string redisConnectionString) =>
        new(
            PostgresConnectionString,
            redisConnectionString,
            KeycloakBaseUrl,
            AdminServiceClientId,
            AdminServiceClientSecret,
            WebhookSigningSecret);

    public async Task<NpgsqlConnection> OpenDbConnectionAsync(CancellationToken ct)
    {
        NpgsqlConnection connection = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        return connection;
    }

    public async Task<HttpClient> CreateKeycloakAdminClientAsync(CancellationToken ct)
    {
        HttpClient http = new() { BaseAddress = new Uri(KeycloakBaseUrl) };
        using FormUrlEncodedContent form = new(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["client_id"] = "admin-cli",
            ["username"] = BootstrapAdminUser,
            ["password"] = BootstrapAdminPassword,
        });

        using HttpResponseMessage resp = await http.PostAsync(
            new Uri("/realms/master/protocol/openid-connect/token", UriKind.Relative),
            form,
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        using JsonDocument doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        string token = doc.RootElement.GetProperty("access_token").GetString()!;
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return http;
    }

    public async Task<SeededUser> CreateVerifiedUserAsync(
        string emailPrefix,
        string password = "OrbitTest!2026",
        string[]? realmRoles = null,
        string[]? requiredActions = null,
        CancellationToken ct = default)
    {
        string email = $"{emailPrefix}-{Guid.NewGuid():N}@orbit.local";
        string subjectId = await CreateKeycloakUserAsync(
            email,
            password,
            emailVerified: true,
            realmRoles: realmRoles ?? ["Buyer"],
            requiredActions: requiredActions,
            ct: ct).ConfigureAwait(false);

        Guid profileId = Guid.CreateVersion7();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        await using NpgsqlConnection conn = await OpenDbConnectionAsync(ct).ConfigureAwait(false);
        await conn.ExecuteAsync(
            new CommandDefinition(
                """
                INSERT INTO identity.user_profiles
                    (id, keycloak_subject_id, email, display_name, email_verified, email_verified_at, status, created_at)
                VALUES
                    (@Id, @SubjectId, @Email, @DisplayName, true, @Now, 'Active', @Now);
                """,
                new { Id = profileId, SubjectId = subjectId, Email = email, DisplayName = emailPrefix, Now = now },
                cancellationToken: ct)).ConfigureAwait(false);

        return new SeededUser(profileId, subjectId, email, password);
    }

    public async Task<string> CreateKeycloakUserAsync(
        string email,
        string password,
        bool emailVerified = true,
        string[]? realmRoles = null,
        string[]? requiredActions = null,
        CancellationToken ct = default)
    {
        using HttpClient admin = await CreateKeycloakAdminClientAsync(ct).ConfigureAwait(false);

        var payload = new
        {
            username = email,
            email,
            firstName = "Orbit",
            lastName = "Tester",
            enabled = true,
            emailVerified,
            requiredActions = requiredActions ?? [],
            credentials = new[]
            {
                new { type = "password", value = password, temporary = false },
            },
        };

        using StringContent content = new(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using HttpResponseMessage createResp = await admin.PostAsync(
            new Uri($"/admin/realms/{RealmName}/users", UriKind.Relative),
            content,
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);

        string location = createResp.Headers.Location!.ToString().TrimEnd('/');
        string subjectId = location[(location.LastIndexOf('/') + 1)..];

        if (realmRoles is { Length: > 0 })
        {
            List<object> roleReps = [];
            foreach (string roleName in realmRoles)
            {
                using HttpResponseMessage roleResp = await admin.GetAsync(
                    new Uri($"/admin/realms/{RealmName}/roles/{Uri.EscapeDataString(roleName)}", UriKind.Relative),
                    ct).ConfigureAwait(false);
                Assert.Equal(HttpStatusCode.OK, roleResp.StatusCode);
                using JsonDocument roleDoc = JsonDocument.Parse(await roleResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                roleReps.Add(new
                {
                    id = roleDoc.RootElement.GetProperty("id").GetString()!,
                    name = roleDoc.RootElement.GetProperty("name").GetString()!,
                });
            }

            using StringContent roleContent = new(JsonSerializer.Serialize(roleReps), Encoding.UTF8, "application/json");
            using HttpResponseMessage mapResp = await admin.PostAsync(
                new Uri($"/admin/realms/{RealmName}/users/{subjectId}/role-mappings/realm", UriKind.Relative),
                roleContent,
                ct).ConfigureAwait(false);
            Assert.Equal(HttpStatusCode.NoContent, mapResp.StatusCode);
        }

        return subjectId;
    }

    public async Task<Guid> SeedUserSessionAsync(
        Guid userProfileId,
        string keycloakSessionId,
        string refreshToken,
        CancellationToken ct)
    {
        Guid sessionId = Guid.CreateVersion7();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string tokenHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken)));

        await using NpgsqlConnection conn = await OpenDbConnectionAsync(ct).ConfigureAwait(false);
        await conn.ExecuteAsync(
            new CommandDefinition(
                """
                INSERT INTO identity.user_sessions
                    (id, user_id, keycloak_session_id, current_refresh_token_hash, rotated_refresh_token_hashes,
                     status, rotation_count, device_info, ip_address, started_at, expires_at)
                VALUES
                    (@Id, @UserId, @KeycloakSessionId, @TokenHash, ARRAY[]::text[],
                     'Active', 0, 'IntegrationTestBrowser', '127.0.0.1', @Now, @ExpiresAt);
                """,
                new
                {
                    Id = sessionId,
                    UserId = userProfileId,
                    KeycloakSessionId = keycloakSessionId,
                    TokenHash = tokenHash,
                    Now = now,
                    ExpiresAt = now.AddHours(12),
                },
                cancellationToken: ct)).ConfigureAwait(false);

        return sessionId;
    }

    public async Task<KeycloakTokenSet> PerformPkceLoginAsync(
        string email,
        string password,
        string acrValues = "1",
        CancellationToken ct = default)
    {
        using HttpClientHandler handler = new() { AllowAutoRedirect = false, UseCookies = false };
        using HttpClient browser = new(handler) { BaseAddress = new Uri(KeycloakBaseUrl) };

        string verifier = CreateCodeVerifier();
        string challenge = CreateS256CodeChallenge(verifier);
        string authUrl = $"/realms/{RealmName}/protocol/openid-connect/auth" +
                         $"?client_id={Uri.EscapeDataString(BffClientId)}" +
                         $"&response_type=code" +
                         $"&scope={Uri.EscapeDataString("openid profile email")}" +
                         $"&redirect_uri={Uri.EscapeDataString(BffRedirectUri)}" +
                         $"&code_challenge={Uri.EscapeDataString(challenge)}" +
                         $"&code_challenge_method=S256" +
                         $"&acr_values={Uri.EscapeDataString(acrValues)}";

        using HttpResponseMessage authPage = await browser.GetAsync(new Uri(authUrl, UriKind.Relative), ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, authPage.StatusCode);

        string cookies = ExtractCookieHeader(authPage);
        string actionUrl = ExtractFormAction(await authPage.Content.ReadAsStringAsync(ct).ConfigureAwait(false));

        using HttpRequestMessage loginReq = new(HttpMethod.Post, actionUrl)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["username"] = email,
                ["password"] = password,
            }),
        };
        if (!string.IsNullOrEmpty(cookies))
        {
            loginReq.Headers.TryAddWithoutValidation("Cookie", cookies);
        }

        using HttpResponseMessage loginResp = await browser.SendAsync(loginReq, ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.Found, loginResp.StatusCode);
        Uri redirect = loginResp.Headers.Location!;
        string? code = HttpUtility.ParseQueryString(redirect.Query)["code"];
        Assert.False(string.IsNullOrWhiteSpace(code));

        return await ExchangeAuthorizationCodeAsync(code!, verifier, ct).ConfigureAwait(false);
    }

    public async Task<KeycloakTokenSet> EnrollTotpAndStepUpLoginAsync(
        string email,
        string password,
        CancellationToken ct = default)
    {
        using HttpClientHandler handler = new() { AllowAutoRedirect = false, UseCookies = false };
        using HttpClient browser = new(handler) { BaseAddress = new Uri(KeycloakBaseUrl) };
        Dictionary<string, string> cookieJar = new(StringComparer.Ordinal);

        // Step 1: Log in with CONFIGURE_TOTP required action -> Keycloak presents TOTP setup form.
        string verifier1 = CreateCodeVerifier();
        string challenge1 = CreateS256CodeChallenge(verifier1);
        string enrollUrl = $"/realms/{RealmName}/protocol/openid-connect/auth" +
                           $"?client_id={Uri.EscapeDataString(BffClientId)}" +
                           $"&response_type=code" +
                           $"&scope={Uri.EscapeDataString("openid profile email")}" +
                           $"&redirect_uri={Uri.EscapeDataString(BffRedirectUri)}" +
                           $"&code_challenge={Uri.EscapeDataString(challenge1)}" +
                           $"&code_challenge_method=S256" +
                           $"&acr_values=1";

        using HttpResponseMessage authPage = await SendWithCookiesAsync(browser, HttpMethod.Get, enrollUrl, null, cookieJar, ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, authPage.StatusCode);
        string loginAction = ExtractFormAction(await authPage.Content.ReadAsStringAsync(ct).ConfigureAwait(false));

        using HttpResponseMessage loginResp = await SendWithCookiesAsync(
            browser,
            HttpMethod.Post,
            loginAction,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["username"] = email,
                ["password"] = password,
            }),
            cookieJar,
            ct).ConfigureAwait(false);

        HttpResponseMessage totpSetupPage = loginResp;
        if (loginResp.StatusCode == HttpStatusCode.Found)
        {
            Uri nextLocation = loginResp.Headers.Location!;
            totpSetupPage = await SendWithCookiesAsync(browser, HttpMethod.Get, nextLocation.ToString(), null, cookieJar, ct).ConfigureAwait(false);
        }

        Assert.Equal(HttpStatusCode.OK, totpSetupPage.StatusCode);
        string totpHtml = await totpSetupPage.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        string totpAction = ExtractFormAction(totpHtml);
        string totpSecret = ExtractHiddenInputValue(totpHtml, "totpSecret");
        string totpCode = ComputeTotpCode(totpSecret, DateTimeOffset.UtcNow);

        using HttpResponseMessage enrollSubmitResp = await SendWithCookiesAsync(
            browser,
            HttpMethod.Post,
            totpAction,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["totp"] = totpCode,
                ["totpSecret"] = totpSecret,
                ["userLabel"] = "IntegrationTestDevice",
            }),
            cookieJar,
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.Found, enrollSubmitResp.StatusCode);

        // Step 2: Re-authenticate on the same SSO browser session with acr_values=2 & max_age=300 (real step-up flow).
        string verifier2 = CreateCodeVerifier();
        string challenge2 = CreateS256CodeChallenge(verifier2);
        string stepUpUrl = $"/realms/{RealmName}/protocol/openid-connect/auth" +
                           $"?client_id={Uri.EscapeDataString(BffClientId)}" +
                           $"&response_type=code" +
                           $"&scope={Uri.EscapeDataString("openid profile email")}" +
                           $"&redirect_uri={Uri.EscapeDataString(BffRedirectUri)}" +
                           $"&code_challenge={Uri.EscapeDataString(challenge2)}" +
                           $"&code_challenge_method=S256" +
                           $"&acr_values=2" +
                           $"&max_age=300";

        using HttpResponseMessage stepUpPage = await SendWithCookiesAsync(browser, HttpMethod.Get, stepUpUrl, null, cookieJar, ct).ConfigureAwait(false);
        string stepUpHtml = await stepUpPage.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        Assert.True(
            stepUpPage.StatusCode == HttpStatusCode.OK,
            $"Expected 200 OK OTP challenge page on step-up, got {(int)stepUpPage.StatusCode}. Body snippet: {stepUpHtml[..Math.Min(500, stepUpHtml.Length)]}");

        string otpAction = ExtractFormAction(stepUpHtml);
        // Use the next 30s time step (accepted via otpPolicyLookAheadWindow=1) to avoid RFC 6238 same-window replay rejection.
        string otpValue = ComputeTotpCode(totpSecret, DateTimeOffset.UtcNow.AddSeconds(30));

        using HttpResponseMessage otpResp = await SendWithCookiesAsync(
            browser,
            HttpMethod.Post,
            otpAction,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["otp"] = otpValue,
            }),
            cookieJar,
            ct).ConfigureAwait(false);

        if (otpResp.StatusCode != HttpStatusCode.Found)
        {
            string otpRespHtml = await otpResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            Assert.Fail($"Expected 302 Found after step-up OTP POST, got {(int)otpResp.StatusCode}. Body snippet: {otpRespHtml[..Math.Min(1000, otpRespHtml.Length)]}");
        }

        Uri finalRedirect = otpResp.Headers.Location!;
        string? authCode = HttpUtility.ParseQueryString(finalRedirect.Query)["code"];
        Assert.False(string.IsNullOrWhiteSpace(authCode));

        return await ExchangeAuthorizationCodeAsync(authCode!, verifier2, ct).ConfigureAwait(false);
    }

    public async Task<BffSignInResult> SignInViaBffAsync(
        HttpClient bffClient,
        string email,
        string password,
        string returnUrl = "/account",
        CancellationToken ct = default)
    {
        using HttpResponseMessage challengeResp = await bffClient.GetAsync(
            new Uri($"/bff/login?returnUrl={Uri.EscapeDataString(returnUrl)}", UriKind.Relative),
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.Redirect, challengeResp.StatusCode);
        Uri keycloakAuthUri = challengeResp.Headers.Location!;

        using HttpClientHandler kcHandler = new() { AllowAutoRedirect = false, UseCookies = false };
        using HttpClient kcBrowser = new(kcHandler);
        Dictionary<string, string> kcCookies = new(StringComparer.Ordinal);

        using HttpResponseMessage loginPage = await SendWithCookiesAsync(
            kcBrowser,
            HttpMethod.Get,
            keycloakAuthUri.ToString(),
            null,
            kcCookies,
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, loginPage.StatusCode);
        string formAction = ExtractFormAction(await loginPage.Content.ReadAsStringAsync(ct).ConfigureAwait(false));

        using HttpResponseMessage loginResp = await SendWithCookiesAsync(
            kcBrowser,
            HttpMethod.Post,
            formAction,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["username"] = email,
                ["password"] = password,
            }),
            kcCookies,
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.Found, loginResp.StatusCode);

        Uri bffCallbackUri = loginResp.Headers.Location!;
        if (bffCallbackUri.AbsolutePath.Contains("/login-actions/", StringComparison.Ordinal))
        {
            using HttpResponseMessage totpPage = await SendWithCookiesAsync(kcBrowser, HttpMethod.Get, bffCallbackUri.ToString(), null, kcCookies, ct).ConfigureAwait(false);
            Assert.Equal(HttpStatusCode.OK, totpPage.StatusCode);
            string totpHtml = await totpPage.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            string totpSecret = ExtractHiddenInputValue(totpHtml, "totpSecret");
            using HttpResponseMessage enrollResp = await SendWithCookiesAsync(
                kcBrowser, HttpMethod.Post, ExtractFormAction(totpHtml),
                new FormUrlEncodedContent(new Dictionary<string, string> { ["totp"] = ComputeTotpCode(totpSecret, DateTimeOffset.UtcNow), ["totpSecret"] = totpSecret, ["userLabel"] = "BffIntegrationDevice" }),
                kcCookies, ct).ConfigureAwait(false);
            Assert.Equal(HttpStatusCode.Found, enrollResp.StatusCode);
            bffCallbackUri = enrollResp.Headers.Location!;
        }
        Assert.StartsWith(BffRedirectUri, bffCallbackUri.ToString(), StringComparison.Ordinal);

        using HttpResponseMessage callbackResp = await bffClient.GetAsync(
            new Uri(bffCallbackUri.PathAndQuery, UriKind.Relative),
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.Redirect, callbackResp.StatusCode);

        string[] setCookies = callbackResp.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? rawCookies)
            ? [.. rawCookies]
            : [];

        // Locate the encrypted session ticket in real Redis and inspect it via BFF's ITicketStore.
        ITicketStore ticketStore = BffFactory.Services.GetRequiredService<ITicketStore>();
        IServer redisServer = Redis.GetServer(Redis.GetEndPoints()[0]);
        List<string> sessionKeys = [.. redisServer.Keys(pattern: "orbit:bff:session:*").Select(k => k.ToString()["orbit:bff:session:".Length..])];

        AuthenticationTicket? matchedTicket = null;
        string? matchedSessionKey = null;
        foreach (string key in sessionKeys)
        {
            AuthenticationTicket? ticket = await ticketStore.RetrieveAsync(key, ct).ConfigureAwait(false);
            if (ticket is not null &&
                string.Equals(ticket.Principal.FindFirst("email")?.Value, email, StringComparison.OrdinalIgnoreCase))
            {
                matchedTicket = ticket;
                matchedSessionKey = key;
                break;
            }
        }

        Assert.NotNull(matchedTicket);
        Assert.NotNull(matchedSessionKey);

        string accessToken = matchedTicket!.Properties.GetTokenValue("access_token")!;
        string refreshToken = matchedTicket.Properties.GetTokenValue("refresh_token")!;
        string sub = matchedTicket.Principal.FindFirst("sub")!.Value;
        string sid = matchedTicket.Principal.FindFirst("sid")!.Value;

        return new BffSignInResult(matchedSessionKey!, setCookies, accessToken, refreshToken, sub, sid);
    }

    public async Task<(HttpStatusCode StatusCode, string Body, KeycloakTokenSet? Tokens)> RefreshTokenAtKeycloakAsync(
        string refreshToken,
        CancellationToken ct)
    {
        using HttpClient http = new() { BaseAddress = new Uri(KeycloakBaseUrl) };
        using FormUrlEncodedContent content = new(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = BffClientId,
            ["client_secret"] = ResolvedBffClientSecret,
            ["refresh_token"] = refreshToken,
        });

        using HttpResponseMessage response = await http.PostAsync(
            new Uri($"/realms/{RealmName}/protocol/openid-connect/token", UriKind.Relative),
            content,
            ct).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            return (response.StatusCode, body, null);
        }

        return (response.StatusCode, body, ParseTokenResponse(body));
    }

    public async Task FlushIdentityOutboxAsync(CancellationToken ct)
    {
        IDbConnectionFactory connectionFactory = ApiFactory.Services.GetRequiredService<IDbConnectionFactory>();
        OutboxSchemaRegistration registration = new(IdentityModule.ModuleName, IdentityModule.SchemaName, connectionFactory);

        while (true)
        {
            OutboxBatchResult result = await _outboxBatchProcessor!
                .ProcessBatchAsync(registration, ct)
                .ConfigureAwait(false);
            if (result.FetchedCount == 0)
            {
                break;
            }
        }
    }

    public async Task<ObservedRabbitMqEvent> WaitForRabbitMqEventAsync(
        Func<ObservedRabbitMqEvent, bool> predicate,
        TimeSpan timeout,
        CancellationToken ct)
    {
        ObservedRabbitMqEvent? match = null;
        bool found = await PollUntilAsync(
            () =>
            {
                match = _observedEvents.FirstOrDefault(predicate);
                return Task.FromResult(match is not null);
            },
            timeout,
            TimeSpan.FromMilliseconds(50),
            ct).ConfigureAwait(false);

        Assert.True(found, $"Timed out after {timeout.TotalSeconds:F1}s waiting for expected RabbitMQ event. Observed: {_observedEvents.Count}");
        return match!;
    }

    public static async Task<bool> PollUntilAsync(
        Func<Task<bool>> condition,
        TimeSpan timeout,
        TimeSpan interval,
        CancellationToken ct)
    {
        Stopwatch sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (await condition().ConfigureAwait(false))
            {
                return true;
            }

            TimeSpan remaining = timeout - sw.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            await Task.Delay(remaining < interval ? remaining : interval, ct).ConfigureAwait(false);
        }

        return await condition().ConfigureAwait(false);
    }

    private async Task<KeycloakTokenSet> ExchangeAuthorizationCodeAsync(string code, string codeVerifier, CancellationToken ct)
    {
        using HttpClient http = new() { BaseAddress = new Uri(KeycloakBaseUrl) };
        using FormUrlEncodedContent form = new(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = BffClientId,
            ["client_secret"] = ResolvedBffClientSecret,
            ["code"] = code,
            ["redirect_uri"] = BffRedirectUri,
            ["code_verifier"] = codeVerifier,
        });

        using HttpResponseMessage resp = await http.PostAsync(
            new Uri($"/realms/{RealmName}/protocol/openid-connect/token", UriKind.Relative),
            form,
            ct).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        return ParseTokenResponse(body);
    }

    private static KeycloakTokenSet ParseTokenResponse(string body)
    {
        using JsonDocument doc = JsonDocument.Parse(body);
        JsonElement root = doc.RootElement;
        string accessToken = root.GetProperty("access_token").GetString()!;
        string refreshToken = root.GetProperty("refresh_token").GetString()!;
        string? idToken = root.TryGetProperty("id_token", out JsonElement idEl) ? idEl.GetString() : null;

        JsonElement payload = DecodeJwtPayload(accessToken);
        string sub = payload.GetProperty("sub").GetString()!;
        string sid = payload.GetProperty("sid").GetString()!;
        string? acr = payload.TryGetProperty("acr", out JsonElement acrEl) ? acrEl.GetString() : null;
        long? authTime = payload.TryGetProperty("auth_time", out JsonElement atEl) && atEl.TryGetInt64(out long at) ? at : null;
        long iat = payload.GetProperty("iat").GetInt64();

        return new KeycloakTokenSet(accessToken, refreshToken, idToken, sub, sid, acr, authTime, iat);
    }

    private async Task ProvisionKeycloakAdminServiceClientAsync(CancellationToken ct)
    {
        using HttpClient admin = await CreateKeycloakAdminClientAsync(ct).ConfigureAwait(false);

        var clientPayload = new
        {
            clientId = AdminServiceClientId,
            enabled = true,
            protocol = "openid-connect",
            publicClient = false,
            clientAuthenticatorType = "client-secret",
            secret = AdminServiceClientSecret,
            serviceAccountsEnabled = true,
            standardFlowEnabled = false,
            directAccessGrantsEnabled = false,
            fullScopeAllowed = true,
        };

        using StringContent createContent = new(JsonSerializer.Serialize(clientPayload), Encoding.UTF8, "application/json");
        using HttpResponseMessage createResp = await admin.PostAsync(
            new Uri($"/admin/realms/{RealmName}/clients", UriKind.Relative),
            createContent,
            ct).ConfigureAwait(false);
        Assert.True(
            createResp.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict,
            $"Unexpected status creating admin service client: {createResp.StatusCode}");

        using HttpResponseMessage clientsResp = await admin.GetAsync(
            new Uri($"/admin/realms/{RealmName}/clients?clientId={AdminServiceClientId}", UriKind.Relative),
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, clientsResp.StatusCode);
        using JsonDocument clientsDoc = JsonDocument.Parse(await clientsResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        string adminClientUuid = clientsDoc.RootElement[0].GetProperty("id").GetString()!;

        using HttpResponseMessage saUserResp = await admin.GetAsync(
            new Uri($"/admin/realms/{RealmName}/clients/{adminClientUuid}/service-account-user", UriKind.Relative),
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, saUserResp.StatusCode);
        using JsonDocument saUserDoc = JsonDocument.Parse(await saUserResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        string saUserId = saUserDoc.RootElement.GetProperty("id").GetString()!;

        using HttpResponseMessage rmClientResp = await admin.GetAsync(
            new Uri($"/admin/realms/{RealmName}/clients?clientId=realm-management", UriKind.Relative),
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, rmClientResp.StatusCode);
        using JsonDocument rmClientDoc = JsonDocument.Parse(await rmClientResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        string rmClientUuid = rmClientDoc.RootElement[0].GetProperty("id").GetString()!;

        string[] neededRoles = ["manage-users", "view-users", "query-users", "view-realm", "manage-realm"];
        List<object> roleReps = [];
        foreach (string roleName in neededRoles)
        {
            using HttpResponseMessage roleResp = await admin.GetAsync(
                new Uri($"/admin/realms/{RealmName}/clients/{rmClientUuid}/roles/{roleName}", UriKind.Relative),
                ct).ConfigureAwait(false);
            Assert.Equal(HttpStatusCode.OK, roleResp.StatusCode);
            using JsonDocument roleDoc = JsonDocument.Parse(await roleResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            roleReps.Add(new
            {
                id = roleDoc.RootElement.GetProperty("id").GetString()!,
                name = roleDoc.RootElement.GetProperty("name").GetString()!,
            });
        }

        using StringContent rolePayload = new(JsonSerializer.Serialize(roleReps), Encoding.UTF8, "application/json");
        using HttpResponseMessage assignResp = await admin.PostAsync(
            new Uri($"/admin/realms/{RealmName}/users/{saUserId}/role-mappings/clients/{rmClientUuid}", UriKind.Relative),
            rolePayload,
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.NoContent, assignResp.StatusCode);

        // Read the actual orbit-bff client secret from Keycloak (realm import keeps placeholder strings verbatim).
        using HttpResponseMessage bffClientsResp = await admin.GetAsync(
            new Uri($"/admin/realms/{RealmName}/clients?clientId={BffClientId}", UriKind.Relative),
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, bffClientsResp.StatusCode);
        using JsonDocument bffClientsDoc = JsonDocument.Parse(await bffClientsResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        string bffClientUuid = bffClientsDoc.RootElement[0].GetProperty("id").GetString()!;

        using HttpResponseMessage bffSecretResp = await admin.GetAsync(
            new Uri($"/admin/realms/{RealmName}/clients/{bffClientUuid}/client-secret", UriKind.Relative),
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, bffSecretResp.StatusCode);
        using JsonDocument bffSecretDoc = JsonDocument.Parse(await bffSecretResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        ResolvedBffClientSecret = bffSecretDoc.RootElement.GetProperty("value").GetString()!;

        var rolesMapperPayload = new
        {
            name = "orbit-realm-roles-to-id-token",
            protocol = "openid-connect",
            protocolMapper = "oidc-usermodel-realm-role-mapper",
            consentRequired = false,
            config = new Dictionary<string, string>
            {
                ["multivalued"] = "true",
                ["userinfo.token.claim"] = "true",
                ["id.token.claim"] = "true",
                ["access.token.claim"] = "true",
                ["claim.name"] = "roles",
                ["jsonType.label"] = "String",
            },
        };
        using StringContent mapperContent = new(JsonSerializer.Serialize(rolesMapperPayload), Encoding.UTF8, "application/json");
        using HttpResponseMessage mapperResp = await admin.PostAsync(
            new Uri($"/admin/realms/{RealmName}/clients/{bffClientUuid}/protocol-mappers/models", UriKind.Relative),
            mapperContent,
            ct).ConfigureAwait(false);
        Assert.True(
            mapperResp.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict,
            $"Unexpected status creating roles protocol mapper: {mapperResp.StatusCode}");
    }

    private async Task MigrateIdentitySchemaAsync(CancellationToken ct)
    {
        Type dbContextType = typeof(IdentityModule).Assembly.GetType(
            "Orbit.Modules.Identity.Infrastructure.Persistence.IdentityDbContext",
            throwOnError: true)!;

        using IServiceScope scope = ApiFactory.Services.CreateScope();
        DbContext dbContext = (DbContext)scope.ServiceProvider.GetRequiredService(dbContextType);
        await dbContext.Database.MigrateAsync(ct).ConfigureAwait(false);
    }

    private async Task InitializeRabbitMqObserverAsync(CancellationToken ct)
    {
        RabbitMqOptions rabbitOptions = new() { ConnectionString = RabbitMqConnectionString, Mandatory = true };
        _rabbitConnectionProvider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        DefaultRoutingKeyResolver routingKeyResolver = new();

        IConnection connection = await _rabbitConnectionProvider.GetConnectionAsync(ct).ConfigureAwait(false);
        _observerChannel = await connection.CreateChannelAsync(cancellationToken: ct).ConfigureAwait(false);

        string exchange = routingKeyResolver.ResolveExchange(IdentityModule.ModuleName);
        await _observerChannel.ExchangeDeclareAsync(exchange, ExchangeType.Topic, durable: true, autoDelete: false, cancellationToken: ct).ConfigureAwait(false);
        await _observerChannel.QueueDeclareAsync(ObserverQueueName, durable: false, exclusive: false, autoDelete: false, cancellationToken: ct).ConfigureAwait(false);
        await _observerChannel.QueueBindAsync(ObserverQueueName, exchange, "#", cancellationToken: ct).ConfigureAwait(false);

        AsyncEventingBasicConsumer consumer = new(_observerChannel);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            string rawJson = Encoding.UTF8.GetString(ea.Body.Span);
            using JsonDocument doc = JsonDocument.Parse(rawJson);
            JsonElement root = doc.RootElement;
            Guid eventId = root.GetProperty("eventId").GetGuid();
            string eventType = root.GetProperty("type").GetString()!;
            string aggregateId = root.GetProperty("aggregateId").GetString()!;
            string payloadJson = root.GetProperty("payload").GetString()!;

            _observedEvents.Enqueue(new ObservedRabbitMqEvent(
                ea.RoutingKey,
                eventType,
                eventId,
                aggregateId,
                payloadJson,
                rawJson));

            await _observerChannel.BasicAckAsync(ea.DeliveryTag, multiple: false).ConfigureAwait(false);
        };

        await _observerChannel.BasicConsumeAsync(ObserverQueueName, autoAck: false, consumer: consumer, cancellationToken: ct).ConfigureAwait(false);

        _rabbitEventPublisher = new RabbitMqEventPublisher(
            _rabbitConnectionProvider,
            rabbitOptions,
            routingKeyResolver,
            new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System,
            NullLogger<RabbitMqEventPublisher>.Instance);

        _outboxBatchProcessor = new OutboxBatchProcessor(
            _rabbitEventPublisher,
            new OutboxPublisherOptions(),
            TimeProvider.System,
            NullLogger<OutboxBatchProcessor>.Instance);
    }

    private static async Task<HttpResponseMessage> SendWithCookiesAsync(
        HttpClient client,
        HttpMethod method,
        string url,
        HttpContent? content,
        Dictionary<string, string> cookieJar,
        CancellationToken ct)
    {
        using HttpRequestMessage request = new(method, url) { Content = content };
        if (cookieJar.Count > 0)
        {
            request.Headers.TryAddWithoutValidation(
                "Cookie",
                string.Join("; ", cookieJar.Select(kvp => $"{kvp.Key}={kvp.Value}")));
        }

        HttpResponseMessage response = await client.SendAsync(request, ct).ConfigureAwait(false);
        if (response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? setCookies))
        {
            foreach (string raw in setCookies)
            {
                string pair = raw.Split(';', 2)[0].Trim();
                int eq = pair.IndexOf('=', StringComparison.Ordinal);
                if (eq > 0)
                {
                    cookieJar[pair[..eq]] = pair[(eq + 1)..];
                }
            }
        }

        return response;
    }

    private static string ExtractCookieHeader(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? setCookies))
        {
            return string.Empty;
        }

        return string.Join("; ", setCookies
            .Select(c => c.Split(';', 2)[0].Trim())
            .Where(static p => !string.IsNullOrEmpty(p)));
    }

    private static string ExtractFormAction(string html)
    {
        Match match = FormActionRegex().Match(html);
        Assert.True(match.Success, "Could not find HTML form action in Keycloak page.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static string ExtractHiddenInputValue(string html, string inputName)
    {
        Regex regex = new($"""<input[^>]*name="{Regex.Escape(inputName)}"[^>]*value="([^"]+)"[^>]*>""", RegexOptions.IgnoreCase);
        Match match = regex.Match(html);
        if (!match.Success)
        {
            Regex reverse = new($"""<input[^>]*value="([^"]+)"[^>]*name="{Regex.Escape(inputName)}"[^>]*>""", RegexOptions.IgnoreCase);
            match = reverse.Match(html);
        }

        Assert.True(match.Success, $"Could not find hidden input '{inputName}' in Keycloak TOTP enrollment HTML.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Security",
        "CA5350:Do Not Use Weak Cryptographic Algorithms",
        Justification = "RFC 6238 TOTP test helper must match Keycloak orbit-realm otpPolicyAlgorithm=HmacSHA1.")]
    private static string ComputeTotpCode(string secret, DateTimeOffset utcNow)
    {
        // Keycloak's totpSecret hidden input is ASCII/UTF-8 raw secret bytes (20 chars) for HmacSHA1.
        byte[] keyBytes = Encoding.UTF8.GetBytes(secret);
        long counter = utcNow.ToUnixTimeSeconds() / 30L;
        Span<byte> counterBytes = stackalloc byte[8];
        for (int i = 7; i >= 0; i--)
        {
            counterBytes[i] = (byte)(counter & 0xFF);
            counter >>= 8;
        }

        byte[] hash = HMACSHA1.HashData(keyBytes, counterBytes);
        int offset = hash[^1] & 0x0F;
        int binaryCode = ((hash[offset] & 0x7F) << 24)
                       | ((hash[offset + 1] & 0xFF) << 16)
                       | ((hash[offset + 2] & 0xFF) << 8)
                       | (hash[offset + 3] & 0xFF);

        int otp = binaryCode % 1_000_000;
        return otp.ToString("D6", CultureInfo.InvariantCulture);
    }

    private static string CreateCodeVerifier()
    {
        Span<byte> bytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(bytes);
        return Base64UrlEncode(bytes);
    }

    private static string CreateS256CodeChallenge(string verifier) =>
        Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    private static string Base64UrlEncode(ReadOnlySpan<byte> bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static JsonElement DecodeJwtPayload(string jwt)
    {
        string[] parts = jwt.Split('.');
        Assert.Equal(3, parts.Length);
        string payload = parts[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
        string json = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
        using JsonDocument doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static string FindRealmFilePath()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, "infra", "keycloak", "orbit-realm.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "infra", "keycloak", "orbit-realm.json"));
    }

    [GeneratedRegex("""<form[^>]*action="([^"]+)"[^>]*>""", RegexOptions.IgnoreCase)]
    private static partial Regex FormActionRegex();
}

public sealed class OrbitApiWebApplicationFactory(
    string postgresConnectionString,
    string redisConnectionString,
    string keycloakBaseUrl,
    string adminClientId,
    string adminClientSecret,
    string webhookSigningSecret) : WebApplicationFactory<OrbitApi::Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        builder.UseSetting("ConnectionStrings:orbit", postgresConnectionString);
        builder.UseSetting("ConnectionStrings:redis", redisConnectionString);
        builder.UseSetting("Identity:Keycloak:BaseUrl", keycloakBaseUrl);
        builder.UseSetting("Identity:Keycloak:Realm", IdentityTestFixture.RealmName);
        builder.UseSetting("Identity:Keycloak:AdminClientId", adminClientId);
        builder.UseSetting("Identity:Keycloak:AdminClientSecret", adminClientSecret);
        builder.UseSetting("Identity:Keycloak:WebhookSigningSecret", webhookSigningSecret);
        builder.UseSetting("Identity:Keycloak:RequireHttpsMetadata", "false");
        builder.UseSetting("Security:SessionRevocation:LocalCacheTtl", "00:00:01.500");
        builder.UseSetting("Security:Impersonation:SigningSecret", IdentityTestFixture.ImpersonationSigningSecret);

        builder.ConfigureServices(services =>
        {
            services.AddSingleton<IStartupFilter, TestSecurityRoutesStartupFilter>();
        });
    }

    private sealed class TestSecurityRoutesStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return app =>
            {
                next(app);
                if (app.Properties.TryGetValue("__EndpointRouteBuilder", out object? raw) &&
                    raw is IEndpointRouteBuilder endpoints)
                {
                    endpoints.MapGet(IdentityTestFixture.TestStepUpPath, () => Results.Ok(new { steppedUp = true }))
                        .RequireAuthorization(StepUpMfaPolicies.Default);

                    endpoints.MapGet(
                        IdentityTestFixture.TestPaymentFailClosedPath,
                        [FailClosedOnRevocationStoreFailure] () => Results.Ok(new { paid = true }))
                        .RequireAuthorization();
                }
            };
        }
    }
}

public sealed class OrbitBffWebApplicationFactory(
    string redisConnectionString,
    string keycloakBaseUrl,
    string bffClientId,
    string bffClientSecret,
    string securityCallbackSecret,
    TestServer apiServer) : WebApplicationFactory<OrbitBff::Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        builder.UseSetting("ConnectionStrings:redis", redisConnectionString);
        builder.UseSetting("Bff:Oidc:Authority", $"{keycloakBaseUrl}/realms/{IdentityTestFixture.RealmName}");
        builder.UseSetting("Bff:Oidc:ClientId", bffClientId);
        builder.UseSetting("Bff:Oidc:ClientSecret", bffClientSecret);
        builder.UseSetting("Bff:Oidc:RequireHttpsMetadata", "false");
        builder.UseSetting("Bff:Security:AllowedOrigins:0", IdentityTestFixture.BffOrigin);
        builder.UseSetting("Bff:Session:RefreshBeforeExpirySeconds", "60");
        builder.UseSetting("Bff:BackchannelLogout:DownstreamPath", "/api/v1/identity/backchannel-logout");
        builder.UseSetting("Bff:SecurityIncidentCallback:Enabled", "true");
        builder.UseSetting("Bff:SecurityIncidentCallback:DownstreamPath", "/api/v1/identity/webhooks/keycloak");
        builder.UseSetting("Bff:SecurityIncidentCallback:SigningSecret", securityCallbackSecret);
        builder.UseSetting("Bff:Impersonation:SigningSecret", IdentityTestFixture.ImpersonationSigningSecret);
        builder.UseSetting("ReverseProxy:Clusters:orbit-api:Destinations:default:Address", IdentityTestFixture.ApiInternalBaseAddress);

        builder.ConfigureServices(services =>
        {
            services.AddHttpClient("OrbitApiBackchannel")
                .ConfigurePrimaryHttpMessageHandler(() => apiServer.CreateHandler());

            services.RemoveAll<IForwarderHttpClientFactory>();
            services.AddSingleton<IForwarderHttpClientFactory>(new TestServerForwarderHttpClientFactory(apiServer));
        });
    }

    private sealed class TestServerForwarderHttpClientFactory(TestServer apiServer) : IForwarderHttpClientFactory
    {
        public HttpMessageInvoker CreateClient(ForwarderHttpClientContext context) =>
            new(apiServer.CreateHandler(), disposeHandler: false);
    }
}
