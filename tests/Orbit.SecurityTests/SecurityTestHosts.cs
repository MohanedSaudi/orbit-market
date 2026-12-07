using System.Collections.Concurrent;
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.RateLimiting;
using System.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

using Orbit.Bff.Sessions;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Security;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Presentation;
using Orbit.Modules.Fulfillment.Infrastructure;
using Orbit.Modules.Fulfillment.Presentation;
using Orbit.Modules.Identity.Infrastructure;
using Orbit.Modules.Identity.Presentation;
using Orbit.Modules.Ordering.Presentation;
using Orbit.Modules.Payments.Infrastructure;
using Orbit.Modules.Payments.Presentation;
using Orbit.Modules.Reporting;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;
using Orbit.Modules.Vendors.Presentation;
using Orbit.Modules.Vendors.Presentation.Stores;

using Yarp.ReverseProxy.Forwarder;

namespace Orbit.SecurityTests;

internal sealed class SecurityBffHost : WebApplicationFactory<Program>
{
    public const string TrustedOrigin = "https://localhost";
    public const string KeycloakAuthority = "https://keycloak.test/realms/orbit";
    public const string ClientId = "orbit-bff";
    public const string ClientSecret = "security-test-bff-secret";
    public const string ApiBaseAddress = "https://orbit-api.internal";

    private readonly Dictionary<string, string?> _extraConfig;

    public SecurityBffHost(Dictionary<string, string?>? extraConfig = null)
    {
        _extraConfig = extraConfig ?? new Dictionary<string, string?>(StringComparer.Ordinal);
        Clock = new ManualTimeProvider(DateTimeOffset.FromUnixTimeSeconds(TimeProvider.System.GetUtcNow().ToUnixTimeSeconds()));
        Keycloak = new FakeKeycloakHandler(KeycloakAuthority, ClientId, ClientSecret, Clock);
    }

    public ManualTimeProvider Clock { get; }

    public InMemoryBffSessionBackend SessionBackend { get; } = new();

    public FakeKeycloakHandler Keycloak { get; }

    public StubDownstreamApiHandler DownstreamApi { get; } = new();

    public HttpClient CreateBffClient(bool allowAutoRedirect = false, bool handleCookies = true) =>
        CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(TrustedOrigin),
            AllowAutoRedirect = allowAutoRedirect,
            HandleCookies = handleCookies,
        });

    public async Task<SignedInSession> SignInAsync(
        HttpClient client,
        string subject = "security-buyer-001",
        string email = "buyer@orbit.eg",
        string name = "Orbit Security Buyer",
        string oidcSid = "kc-sec-sid-001",
        string acr = "1",
        string[]? roles = null,
        CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage loginResponse = await client.GetAsync(
            new Uri("/bff/login?returnUrl=/account", UriKind.Relative),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Redirect, loginResponse.StatusCode);

        Uri authorizeUri = loginResponse.Headers.Location!;
        System.Collections.Specialized.NameValueCollection query = HttpUtility.ParseQueryString(authorizeUri.Query);
        string state = query["state"]!;
        string nonce = query["nonce"]!;
        string codeChallenge = query["code_challenge"]!;
        Assert.Equal("S256", query["code_challenge_method"]);

        string code = Keycloak.IssueAuthorizationCode(
            codeChallenge,
            nonce,
            subject,
            email,
            name,
            oidcSid,
            acr,
            roles ?? ["Buyer"]);

        using HttpResponseMessage callbackResponse = await client.GetAsync(
            new Uri($"/signin-oidc?code={Uri.EscapeDataString(code)}&state={Uri.EscapeDataString(state)}", UriKind.Relative),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Redirect, callbackResponse.StatusCode);

        string[] setCookies = callbackResponse.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? raw)
            ? [.. raw]
            : [];

        return new SignedInSession(
            setCookies,
            Keycloak.LastIssuedAccessToken!,
            Keycloak.LastIssuedRefreshToken!,
            Keycloak.LastIssuedIdToken!,
            oidcSid);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            Dictionary<string, string?> settings = new(StringComparer.Ordinal)
            {
                ["Bff:Oidc:Authority"] = KeycloakAuthority,
                ["Bff:Oidc:ClientId"] = ClientId,
                ["Bff:Oidc:ClientSecret"] = ClientSecret,
                ["Bff:Oidc:RequireHttpsMetadata"] = "true",
                ["Bff:Security:AllowedOrigins:0"] = TrustedOrigin,
                ["Bff:Security:AllowedOrigins:1"] = "https://localhost:5001",
                ["ReverseProxy:Clusters:orbit-api:Destinations:default:Address"] = ApiBaseAddress,
            };

            foreach (KeyValuePair<string, string?> pair in _extraConfig)
            {
                settings[pair.Key] = pair.Value;
            }

            config.AddInMemoryCollection(settings);
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);

            services.RemoveAll<IBffSessionBackend>();
            services.AddSingleton<IBffSessionBackend>(SessionBackend);

            services.Configure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme, options =>
            {
                options.BackchannelHttpHandler = Keycloak;
            });

            services.AddHttpClient("BffOidcToken")
                .ConfigurePrimaryHttpMessageHandler(() => Keycloak);

            services.AddHttpClient("OrbitApiBackchannel")
                .ConfigurePrimaryHttpMessageHandler(() => DownstreamApi);

            services.RemoveAll<IForwarderHttpClientFactory>();
            services.AddSingleton<IForwarderHttpClientFactory>(new StubForwarderHttpClientFactory(DownstreamApi));
        });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Keycloak.Dispose();
            DownstreamApi.Dispose();
        }

        base.Dispose(disposing);
    }
}

internal sealed class SecurityApiHost : IAsyncDisposable
{
    public const string PaymobSecret = "paymob-security-test-hmac-secret";
    public const string BostaSecret = "bosta-security-test-hmac-secret";
    public const string AramexSecret = "aramex-security-test-hmac-secret";
    public const string KeycloakSecret = "keycloak-security-test-hmac-secret";

    private const string DummyConnectionString = "Host=127.0.0.1;Port=5432;Database=orbit_security_stub;Username=stub;Password=stub";

    private readonly WebApplication _app;

    private SecurityApiHost(
        WebApplication app,
        HttpClient client,
        ManualTimeProvider clock,
        StubVendorsApi vendorsApi)
    {
        _app = app;
        Client = client;
        Clock = clock;
        VendorsApi = vendorsApi;
    }

    public HttpClient Client { get; }

    public ManualTimeProvider Clock { get; }

    public StubVendorsApi VendorsApi { get; }

    public IServiceProvider Services => _app.Services;

    public static async Task<SecurityApiHost> CreateAsync(
        DateTimeOffset? initialUtc = null,
        bool useStubDispatcher = false,
        CancellationToken cancellationToken = default)
    {
        ManualTimeProvider clock = new(initialUtc ?? new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        StubVendorsApi vendorsApi = new();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();

        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Payments:Paymob:WebhookHmacSecret"] = PaymobSecret,
            ["Fulfillment:Bosta:WebhookHmacSecret"] = BostaSecret,
            ["Fulfillment:Aramex:WebhookHmacSecret"] = AramexSecret,
            ["Identity:Keycloak:WebhookSigningSecret"] = KeycloakSecret,
        });

        builder.Services.AddProblemDetails();
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddSingleton<IVendorsApi>(vendorsApi);

        builder.Services.AddPaymentsModule(DummyConnectionString, builder.Configuration);
        builder.Services.AddFulfillmentModule(DummyConnectionString, builder.Configuration);
        builder.Services.AddIdentityModule(DummyConnectionString, builder.Configuration);

        builder.Services.RemoveAll<TimeProvider>();
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.RemoveAll<IVendorsApi>();
        builder.Services.AddSingleton<IVendorsApi>(vendorsApi);

        if (useStubDispatcher)
        {
            builder.Services.RemoveAll<IDispatcher>();
            builder.Services.AddScoped<IDispatcher, StubOkDispatcher>();
        }

        builder.Services
            .AddAuthentication(SecurityStubAuthHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, SecurityStubAuthHandler>(SecurityStubAuthHandler.SchemeName, _ => { });

        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy(IdentityPolicies.AdminOnly, policy => policy.RequireRole("Admin"));
            options.AddStepUpMfaPolicy();
        });
        builder.Services.AddVendorsAuthorization();
        builder.Services.AddCatalogAuthorization();
        builder.Services.AddOrderingAuthorization();
        builder.Services.AddPaymentsAuthorization(builder.Configuration);
        builder.Services.AddFulfillmentAuthorization();
        builder.Services.AddReportingAuthorization();
        builder.Services.AddSingleton<IAuthorizationHandler, SecurityStepUpAuthHandler>();

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddFixedWindowLimiter(IdentityPolicies.RegistrationRateLimit, limiter =>
            {
                limiter.PermitLimit = 10;
                limiter.Window = TimeSpan.FromMinutes(1);
                limiter.QueueLimit = 0;
            });
        });

        WebApplication app = builder.Build();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapVendorsEndpoints();
        app.MapCatalogEndpoints();
        app.MapOrderingEndpoints();
        app.MapPaymentsEndpoints();
        app.MapFulfillmentEndpoints();
        app.MapReportingEndpoints();
        app.MapIdentityEndpoints();

        await app.StartAsync(cancellationToken);
        return new SecurityApiHost(app, app.GetTestClient(), clock, vendorsApi);
    }

    public static HttpRequestMessage CreateAuthenticatedRequest(
        HttpMethod method,
        string path,
        Guid userId,
        string[] roles,
        string acr = "2",
        DateTimeOffset? authTime = null,
        string? jsonBody = null)
    {
        HttpRequestMessage request = new(method, new Uri(path, UriKind.Relative));
        request.Headers.Add(SecurityStubAuthHandler.SubjectHeader, userId.ToString("D", CultureInfo.InvariantCulture));
        request.Headers.Add(SecurityStubAuthHandler.AcrHeader, acr);
        if (authTime.HasValue)
        {
            request.Headers.Add(
                SecurityStubAuthHandler.AuthTimeHeader,
                authTime.Value.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
        }

        if (roles.Length > 0)
        {
            request.Headers.Add(SecurityStubAuthHandler.RolesHeader, string.Join(',', roles));
        }

        if (jsonBody is not null)
        {
            request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        }

        return request;
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

internal sealed record SignedInSession(
    IReadOnlyList<string> SetCookieHeaders,
    string AccessToken,
    string RefreshToken,
    string IdToken,
    string OidcSessionId);

internal sealed class ManualTimeProvider(DateTimeOffset initialUtc) : TimeProvider
{
    private DateTimeOffset _utcNow = initialUtc;

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
}

internal sealed class StubVendorsApi : IVendorsApi
{
    private readonly ConcurrentDictionary<(Guid StoreId, Guid UserId), bool> _members = new();

    public void AddMembership(Guid storeId, Guid userId) => _members[(storeId, userId)] = true;

    public Task<StoreDto?> GetStoreAsync(Guid storeId, CancellationToken cancellationToken) =>
        Task.FromResult<StoreDto?>(null);

    public Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken cancellationToken) =>
        Task.FromResult(true);

    public Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(_members.ContainsKey((storeId, userId)));
}

internal sealed class StubOkDispatcher : IDispatcher
{
    private static readonly Error AuthorizedStubError =
        Error.NotFound("SecurityTest.AuthorizedStub", "Request passed authorization.");

    public Task<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken)
        where TResponse : Result
    {
        if (typeof(TResponse) == typeof(Result))
        {
            return Task.FromResult((TResponse)(object)Result.Success());
        }

        Type valueType = typeof(TResponse).GetGenericArguments()[0];
        System.Reflection.MethodInfo failureMethod = typeof(Result)
            .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Single(m => m.Name == nameof(Result.Failure) && m.IsGenericMethodDefinition && m.GetParameters().Length == 1)
            .MakeGenericMethod(valueType);
        TResponse failure = (TResponse)failureMethod.Invoke(null, [AuthorizedStubError])!;
        return Task.FromResult(failure);
    }

    public Task<Result> SendAsync(object request, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success());

    public Task PublishAsync<TNotification>(TNotification notification, CancellationToken cancellationToken)
        where TNotification : INotification =>
        Task.CompletedTask;

    public Task PublishAsync(object notification, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}

internal sealed class SecurityStepUpAuthHandler(TimeProvider clock) : AuthorizationHandler<StepUpMfaRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        StepUpMfaRequirement requirement)
    {
        string? acrRaw = context.User.FindFirst("acr")?.Value;
        string? authTimeRaw = context.User.FindFirst("auth_time")?.Value;

        if (int.TryParse(acrRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int acr) &&
            acr >= requirement.MinimumAcr &&
            long.TryParse(authTimeRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long authTimeUnix))
        {
            DateTimeOffset authTime = DateTimeOffset.FromUnixTimeSeconds(authTimeUnix);
            if ((clock.GetUtcNow() - authTime) <= TimeSpan.FromSeconds(requirement.MaxAgeSeconds))
            {
                context.Succeed(requirement);
            }
        }

        return Task.CompletedTask;
    }
}

internal sealed class SecurityStubAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "SecurityTestStubAuth";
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

        List<Claim> claims =
        [
            new("user_id", sub.ToString()),
            new("sub", sub.ToString()),
        ];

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
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}

internal sealed class InMemoryBffSessionBackend : IBffSessionBackend
{
    private readonly ConcurrentDictionary<string, byte[]> _tickets = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, HashSet<string>> _sidIndex = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _revokedSids = new(StringComparer.Ordinal);
    private readonly Lock _indexSync = new();

    public Task<byte[]?> GetTicketAsync(string key, CancellationToken cancellationToken)
    {
        _tickets.TryGetValue(key, out byte[]? value);
        return Task.FromResult(value);
    }

    public Task SetTicketAsync(string key, byte[] protectedTicket, TimeSpan ttl, string? oidcSessionId, CancellationToken cancellationToken)
    {
        _tickets[key] = protectedTicket;
        if (!string.IsNullOrWhiteSpace(oidcSessionId))
        {
            lock (_indexSync)
            {
                HashSet<string> keys = _sidIndex.GetOrAdd(oidcSessionId, static _ => new HashSet<string>(StringComparer.Ordinal));
                keys.Add(key);
            }
        }

        return Task.CompletedTask;
    }

    public Task RemoveTicketAsync(string key, CancellationToken cancellationToken)
    {
        _tickets.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<string>> RemoveByOidcSessionIdAsync(string oidcSessionId, CancellationToken cancellationToken)
    {
        List<string> removed = [];
        lock (_indexSync)
        {
            if (_sidIndex.TryRemove(oidcSessionId, out HashSet<string>? keys))
            {
                foreach (string key in keys)
                {
                    if (_tickets.TryRemove(key, out _))
                    {
                        removed.Add(key);
                    }
                }
            }
        }

        return Task.FromResult<IReadOnlyList<string>>(removed);
    }

    public Task MarkOidcSessionRevokedAsync(string oidcSessionId, TimeSpan ttl, CancellationToken cancellationToken)
    {
        _revokedSids[oidcSessionId] = true;
        return Task.CompletedTask;
    }

    public Task<bool> IsOidcSessionRevokedAsync(string oidcSessionId, CancellationToken cancellationToken) =>
        Task.FromResult(_revokedSids.ContainsKey(oidcSessionId));

    public Task<IAsyncDisposable?> TryAcquireRefreshLockAsync(string key, TimeSpan ttl, CancellationToken cancellationToken) =>
        Task.FromResult<IAsyncDisposable?>(new NoOpDisposable());

    private sealed class NoOpDisposable : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

internal sealed class StubForwarderHttpClientFactory(HttpMessageHandler handler) : IForwarderHttpClientFactory
{
    public HttpMessageInvoker CreateClient(ForwarderHttpClientContext context) =>
        new(handler, disposeHandler: false);
}

internal sealed record CapturedDownstreamRequest(HttpMethod Method, Uri RequestUri, string? AuthorizationHeader);

internal sealed class StubDownstreamApiHandler : HttpMessageHandler
{
    private readonly ConcurrentQueue<CapturedDownstreamRequest> _captured = new();

    public IReadOnlyList<CapturedDownstreamRequest> CapturedRequests => [.. _captured];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        _captured.Enqueue(new CapturedDownstreamRequest(
            request.Method,
            request.RequestUri!,
            request.Headers.Authorization?.ToString()));

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"ok\":true}", Encoding.UTF8, "application/json"),
        });
    }
}

internal sealed class FakeKeycloakHandler : HttpMessageHandler
{
    private static readonly string[] ResponseTypesSupported = ["code"];
    private static readonly string[] SubjectTypesSupported = ["public"];
    private static readonly string[] IdTokenSigningAlgValuesSupported = ["RS256"];
    private static readonly string[] CodeChallengeMethodsSupported = ["S256"];

    private readonly string _authority;
    private readonly string _clientId;
    private readonly string _clientSecret;
    private readonly TimeProvider _clock;
    private readonly RSA _rsa = RSA.Create(2048);
    private readonly RsaSecurityKey _signingKey;
    private readonly ConcurrentDictionary<string, AuthCodeRecord> _codes = new(StringComparer.Ordinal);

    public FakeKeycloakHandler(string authority, string clientId, string clientSecret, TimeProvider clock)
    {
        _authority = authority.TrimEnd('/');
        _clientId = clientId;
        _clientSecret = clientSecret;
        _clock = clock;
        _signingKey = new RsaSecurityKey(_rsa) { KeyId = "orbit-sec-kid-1" };
    }

    public string? LastIssuedAccessToken { get; private set; }

    public string? LastIssuedRefreshToken { get; private set; }

    public string? LastIssuedIdToken { get; private set; }

    public string IssueAuthorizationCode(
        string codeChallenge,
        string nonce,
        string subject,
        string email,
        string name,
        string oidcSid,
        string acr,
        string[] roles)
    {
        string code = $"sec-code-{Guid.NewGuid():N}";
        _codes[code] = new AuthCodeRecord(codeChallenge, nonce, subject, email, name, oidcSid, acr, roles);
        return code;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string path = request.RequestUri!.AbsolutePath;

        if (path.EndsWith("/.well-known/openid-configuration", StringComparison.Ordinal))
        {
            string discovery = JsonSerializer.Serialize(new
            {
                issuer = _authority,
                authorization_endpoint = $"{_authority}/protocol/openid-connect/auth",
                token_endpoint = $"{_authority}/protocol/openid-connect/token",
                jwks_uri = $"{_authority}/protocol/openid-connect/certs",
                end_session_endpoint = $"{_authority}/protocol/openid-connect/logout",
                response_types_supported = ResponseTypesSupported,
                subject_types_supported = SubjectTypesSupported,
                id_token_signing_alg_values_supported = IdTokenSigningAlgValuesSupported,
                code_challenge_methods_supported = CodeChallengeMethodsSupported,
            });
            return JsonResponse(HttpStatusCode.OK, discovery);
        }

        if (path.EndsWith("/protocol/openid-connect/certs", StringComparison.Ordinal))
        {
            RSAParameters parameters = _rsa.ExportParameters(includePrivateParameters: false);
            string jwks = JsonSerializer.Serialize(new
            {
                keys = new[]
                {
                    new
                    {
                        kty = "RSA",
                        use = "sig",
                        kid = _signingKey.KeyId,
                        alg = "RS256",
                        n = Base64UrlEncoder.Encode(parameters.Modulus!),
                        e = Base64UrlEncoder.Encode(parameters.Exponent!),
                    },
                },
            });
            return JsonResponse(HttpStatusCode.OK, jwks);
        }

        if (path.EndsWith("/protocol/openid-connect/token", StringComparison.Ordinal))
        {
            string body = await request.Content!.ReadAsStringAsync(cancellationToken);
            System.Collections.Specialized.NameValueCollection form = HttpUtility.ParseQueryString(body);

            if (!string.Equals(form["client_id"], _clientId, StringComparison.Ordinal) ||
                !string.Equals(form["client_secret"], _clientSecret, StringComparison.Ordinal))
            {
                return JsonResponse(HttpStatusCode.Unauthorized, "{\"error\":\"invalid_client\"}");
            }

            string? code = form["code"];
            string? codeVerifier = form["code_verifier"];
            if (string.IsNullOrEmpty(code) || !_codes.TryRemove(code, out AuthCodeRecord? record) || string.IsNullOrEmpty(codeVerifier))
            {
                return JsonResponse(HttpStatusCode.BadRequest, "{\"error\":\"invalid_grant\"}");
            }

            string computedChallenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)));
            if (!string.Equals(computedChallenge, record.CodeChallenge, StringComparison.Ordinal))
            {
                return JsonResponse(HttpStatusCode.BadRequest, "{\"error\":\"invalid_grant\"}");
            }

            DateTimeOffset now = _clock.GetUtcNow();
            DateTimeOffset expires = now.AddMinutes(5);
            List<Claim> idClaims =
            [
                new(JwtRegisteredClaimNames.Sub, record.Subject),
                new(JwtRegisteredClaimNames.Email, record.Email),
                new("name", record.Name),
                new("sid", record.OidcSid),
                new("acr", record.Acr),
                new(JwtRegisteredClaimNames.Iat, now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture), ClaimValueTypes.Integer64),
                new(JwtRegisteredClaimNames.AuthTime, now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture), ClaimValueTypes.Integer64),
                new(JwtRegisteredClaimNames.Nonce, record.Nonce),
            ];
            foreach (string role in record.Roles)
            {
                idClaims.Add(new Claim("roles", role));
            }

            string idToken = WriteJwt(idClaims, _clientId, now, expires);
            string accessToken = WriteJwt([new Claim(JwtRegisteredClaimNames.Sub, record.Subject), new Claim("sid", record.OidcSid)], "orbit-api", now, expires);
            string refreshToken = $"rt-sec-{Guid.NewGuid():N}";

            LastIssuedIdToken = idToken;
            LastIssuedAccessToken = accessToken;
            LastIssuedRefreshToken = refreshToken;

            string payload = JsonSerializer.Serialize(new
            {
                access_token = accessToken,
                refresh_token = refreshToken,
                id_token = idToken,
                token_type = "Bearer",
                expires_in = 300,
            });
            return JsonResponse(HttpStatusCode.OK, payload);
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private string WriteJwt(IEnumerable<Claim> claims, string audience, DateTimeOffset now, DateTimeOffset expires)
    {
        JwtSecurityToken token = new(
            issuer: _authority,
            audience: audience,
            claims: claims,
            notBefore: now.UtcDateTime,
            expires: expires.UtcDateTime,
            signingCredentials: new SigningCredentials(_signingKey, SecurityAlgorithms.RsaSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, string json) =>
        new(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _rsa.Dispose();
        }

        base.Dispose(disposing);
    }

    private sealed record AuthCodeRecord(
        string CodeChallenge,
        string Nonce,
        string Subject,
        string Email,
        string Name,
        string OidcSid,
        string Acr,
        string[] Roles);
}
