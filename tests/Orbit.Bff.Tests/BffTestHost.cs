using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;

using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

using Orbit.Bff.Impersonation;
using Orbit.Bff.Sessions;

using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Extensions.Logging;

using Yarp.ReverseProxy.Forwarder;

namespace Orbit.Bff.Tests;

internal sealed class BffTestHost : WebApplicationFactory<Program>
{
    public const string TrustedOrigin = "https://localhost";
    public const string KeycloakAuthority = "https://keycloak.test/realms/orbit";
    public const string ClientId = "orbit-bff";
    public const string ClientSecret = "test-bff-client-secret";
    public const string ApiBaseAddress = "https://orbit-api.internal";
    public const string SecurityCallbackSecret = "test-bff-security-incident-secret";
    public const string ImpersonationSigningSecret = "test-orbit-impersonation-hmac-signing-key-2026";

    public ManualTimeProvider Clock { get; } = new(DateTimeOffset.FromUnixTimeSeconds(TimeProvider.System.GetUtcNow().ToUnixTimeSeconds()));

    public InMemoryBffSessionBackend SessionBackend { get; } = new();

    public TestImpersonationAuditStream AuditStream { get; } = new();

    public CapturingBffLogSink Logs { get; } = new();

    public FakeKeycloakHandler Keycloak { get; }

    public StubDownstreamApiHandler DownstreamApi { get; } = new();

    public BffTestHost()
    {
        Keycloak = new FakeKeycloakHandler(KeycloakAuthority, ClientId, ClientSecret, Clock);
    }

    public HttpClient CreateBffClient(bool allowAutoRedirect = false, bool handleCookies = true)
    {
        return CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(TrustedOrigin),
            AllowAutoRedirect = allowAutoRedirect,
            HandleCookies = handleCookies,
        });
    }

    public async Task<SignedInSession> SignInAsync(
        HttpClient client,
        string subject = "user-001",
        string email = "buyer@orbit.eg",
        string name = "Orbit Buyer",
        string oidcSid = "kc-sid-001",
        string acr = "1",
        string[]? roles = null,
        int accessTokenLifespanSeconds = 300)
    {
        using HttpResponseMessage loginResponse = await client.GetAsync(new Uri("/bff/login?returnUrl=/account", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, loginResponse.StatusCode);

        Uri authorizeUri = loginResponse.Headers.Location!;
        System.Collections.Specialized.NameValueCollection query = HttpUtility.ParseQueryString(authorizeUri.Query);
        string state = query["state"]!;
        string nonce = query["nonce"]!;
        string codeChallenge = query["code_challenge"]!;
        Assert.Equal("S256", query["code_challenge_method"]);

        string code = Keycloak.IssueAuthorizationCode(
            codeChallenge: codeChallenge,
            nonce: nonce,
            subject: subject,
            email: email,
            name: name,
            oidcSid: oidcSid,
            acr: acr,
            roles: roles ?? ["Buyer"],
            accessTokenLifespanSeconds: accessTokenLifespanSeconds);

        using HttpResponseMessage callbackResponse = await client.GetAsync(
            new Uri($"/signin-oidc?code={Uri.EscapeDataString(code)}&state={Uri.EscapeDataString(state)}", UriKind.Relative));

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
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Bff:Oidc:Authority"] = KeycloakAuthority,
                ["Bff:Oidc:ClientId"] = ClientId,
                ["Bff:Oidc:ClientSecret"] = ClientSecret,
                ["Bff:Oidc:RequireHttpsMetadata"] = "true",
                ["Bff:Security:AllowedOrigins:0"] = TrustedOrigin,
                ["Bff:Security:AllowedOrigins:1"] = "https://localhost:5001",
                ["Bff:Session:RefreshBeforeExpirySeconds"] = "60",
                ["Bff:BackchannelLogout:DownstreamPath"] = "/api/v1/identity/backchannel-logout",
                ["Bff:SecurityIncidentCallback:Enabled"] = "true",
                ["Bff:SecurityIncidentCallback:DownstreamPath"] = "/api/v1/identity/webhooks/keycloak",
                ["Bff:SecurityIncidentCallback:SigningSecret"] = SecurityCallbackSecret,
                ["Bff:Impersonation:SigningSecret"] = ImpersonationSigningSecret,
                ["Bff:Impersonation:DefaultDurationMinutes"] = "15",
                ["Bff:Impersonation:MaxDurationMinutes"] = "30",
                ["ReverseProxy:Clusters:orbit-api:Destinations:default:Address"] = ApiBaseAddress,
            });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);

            services.RemoveAll<IBffSessionBackend>();
            services.AddSingleton<IBffSessionBackend>(SessionBackend);

            services.RemoveAll<IImpersonationAuditStream>();
            services.AddSingleton<IImpersonationAuditStream>(AuditStream);

            // Isolate Serilog per test host so parallel xUnit tests never overwrite static Serilog.Log.Logger.
            services.RemoveAll<ILoggerProvider>();
            services.RemoveAll<ILoggerFactory>();
            services.AddSingleton<ILoggerFactory>(_ =>
            {
                Serilog.ILogger hostLogger = new LoggerConfiguration()
                    .MinimumLevel.Information()
                    .Enrich.FromLogContext()
                    .WriteTo.Sink(Logs)
                    .CreateLogger();

                return new SerilogLoggerFactory(hostLogger, dispose: true);
            });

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

internal sealed class InMemoryBffSessionBackend : IBffSessionBackend
{
    private readonly ConcurrentDictionary<string, byte[]> _tickets = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, HashSet<string>> _sidIndex = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _revokedSids = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.Ordinal);
    private readonly Lock _indexSync = new();

    public IReadOnlyDictionary<string, byte[]> StoredTickets => _tickets;

    public IReadOnlyCollection<string> RevokedSids => [.. _revokedSids.Keys];

    public Task<byte[]?> GetTicketAsync(string key, CancellationToken cancellationToken)
    {
        _tickets.TryGetValue(key, out byte[]? value);
        return Task.FromResult(value);
    }

    public Task SetTicketAsync(
        string key,
        byte[] protectedTicket,
        TimeSpan ttl,
        string? oidcSessionId,
        CancellationToken cancellationToken)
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

    public Task<bool> IsOidcSessionRevokedAsync(string oidcSessionId, CancellationToken cancellationToken)
    {
        return Task.FromResult(_revokedSids.ContainsKey(oidcSessionId));
    }

    public async Task<IAsyncDisposable?> TryAcquireRefreshLockAsync(string key, TimeSpan ttl, CancellationToken cancellationToken)
    {
        SemaphoreSlim gate = _locks.GetOrAdd(key, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        return new SemaphoreReleaser(gate);
    }

    private sealed class SemaphoreReleaser(SemaphoreSlim gate) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            gate.Release();
            return ValueTask.CompletedTask;
        }
    }
}

internal sealed class StubForwarderHttpClientFactory(HttpMessageHandler handler) : IForwarderHttpClientFactory
{
    public HttpMessageInvoker CreateClient(ForwarderHttpClientContext context)
    {
        return new HttpMessageInvoker(handler, disposeHandler: false);
    }
}

internal sealed record CapturedDownstreamRequest(
    HttpMethod Method,
    Uri RequestUri,
    string? AuthorizationHeader,
    string? CookieHeader,
    string Body,
    IReadOnlyDictionary<string, string>? Headers = null);

internal sealed class StubDownstreamApiHandler : HttpMessageHandler
{
    private readonly ConcurrentQueue<CapturedDownstreamRequest> _captured = new();

    public IReadOnlyList<CapturedDownstreamRequest> CapturedRequests => [.. _captured];

    public Func<HttpRequestMessage, string, HttpResponseMessage?>? CustomResponder { get; set; }

    public void Clear()
    {
        while (_captured.TryDequeue(out _))
        {
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string body = request.Content is null
            ? string.Empty
            : await request.Content.ReadAsStringAsync(cancellationToken);

        string? authHeader = request.Headers.Authorization?.ToString();
        string? cookieHeader = request.Headers.TryGetValues("Cookie", out IEnumerable<string>? cookies)
            ? string.Join("; ", cookies)
            : null;

        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, IEnumerable<string>> header in request.Headers)
        {
            headers[header.Key] = string.Join(", ", header.Value);
        }

        _captured.Enqueue(new CapturedDownstreamRequest(
            request.Method,
            request.RequestUri!,
            authHeader,
            cookieHeader,
            body,
            headers));

        if (CustomResponder is not null)
        {
            HttpResponseMessage? custom = CustomResponder(request, body);
            if (custom is not null)
            {
                return custom;
            }
        }

        HttpResponseMessage response = new(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"ok\":true}", Encoding.UTF8, "application/json"),
        };
        return response;
    }
}

internal sealed class TestImpersonationAuditStream : IImpersonationAuditStream
{
    private readonly ConcurrentQueue<ImpersonationAuditEntry> _entries = new();

    public IReadOnlyList<ImpersonationAuditEntry> Entries => [.. _entries];

    public Exception? NextException { get; set; }

    public Task AppendAsync(ImpersonationAuditEntry entry, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (NextException is not null)
        {
            throw NextException;
        }

        _entries.Enqueue(entry);
        return Task.CompletedTask;
    }
}

internal sealed record CapturedBffLog(
    LogEventLevel Level,
    string Message,
    IReadOnlyDictionary<string, string> Properties);

internal sealed class CapturingBffLogSink : ILogEventSink
{
    private readonly ConcurrentQueue<CapturedBffLog> _logs = new();

    public IReadOnlyList<CapturedBffLog> Entries => [.. _logs];

    public void Emit(LogEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);

        Dictionary<string, string> props = new(StringComparer.Ordinal);
        foreach (KeyValuePair<string, LogEventPropertyValue> pair in logEvent.Properties)
        {
            props[pair.Key] = pair.Value is ScalarValue scalar && scalar.Value is not null
                ? scalar.Value.ToString() ?? string.Empty
                : pair.Value.ToString();
        }

        _logs.Enqueue(new CapturedBffLog(
            logEvent.Level,
            logEvent.RenderMessage(System.Globalization.CultureInfo.InvariantCulture),
            props));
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
    private readonly ConcurrentDictionary<string, RefreshRecord> _refreshTokens = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _usedRefreshTokens = new(StringComparer.Ordinal);
    private int _refreshCallCount;
    private int _tokenSequence;

    public FakeKeycloakHandler(string authority, string clientId, string clientSecret, TimeProvider clock)
    {
        _authority = authority.TrimEnd('/');
        _clientId = clientId;
        _clientSecret = clientSecret;
        _clock = clock;
        _signingKey = new RsaSecurityKey(_rsa) { KeyId = "orbit-test-kid-1" };
    }

    public int RefreshCallCount => Volatile.Read(ref _refreshCallCount);

    public int RefreshReuseDetections { get; private set; }

    public string? LastIssuedAccessToken { get; private set; }

    public string? LastIssuedRefreshToken { get; private set; }

    public string? LastIssuedIdToken { get; private set; }

    public TimeSpan RefreshLatency { get; set; } = TimeSpan.Zero;

    public void MarkRefreshTokenAlreadyRotated(string refreshToken)
    {
        _refreshTokens.TryRemove(refreshToken, out _);
        _usedRefreshTokens[refreshToken] = true;
    }

    public string IssueAuthorizationCode(
        string codeChallenge,
        string nonce,
        string subject,
        string email,
        string name,
        string oidcSid,
        string acr,
        string[] roles,
        int accessTokenLifespanSeconds)
    {
        string code = $"code-{Guid.NewGuid():N}";
        _codes[code] = new AuthCodeRecord(
            codeChallenge,
            nonce,
            subject,
            email,
            name,
            oidcSid,
            acr,
            roles,
            accessTokenLifespanSeconds);
        return code;
    }

    public string CreateSignedLogoutToken(
        string? oidcSid,
        string? subject = "user-001",
        bool includeBackchannelEvent = true,
        bool includeNonce = false,
        string? audienceOverride = null)
    {
        DateTimeOffset now = _clock.GetUtcNow();
        List<Claim> claims =
        [
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(JwtRegisteredClaimNames.Iat, now.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture), ClaimValueTypes.Integer64),
        ];

        if (subject is not null)
        {
            claims.Add(new Claim(JwtRegisteredClaimNames.Sub, subject));
        }

        if (oidcSid is not null)
        {
            claims.Add(new Claim("sid", oidcSid));
        }

        if (includeBackchannelEvent)
        {
            claims.Add(new Claim("events", "{\"http://schemas.openid.net/event/backchannel-logout\":{}}", JsonClaimValueTypes.Json));
        }

        if (includeNonce)
        {
            claims.Add(new Claim(JwtRegisteredClaimNames.Nonce, "forbidden-nonce"));
        }

        return WriteJwt(claims, audienceOverride ?? _clientId, now, now.AddMinutes(5));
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
            string? grantType = form["grant_type"];

            if (!string.Equals(form["client_id"], _clientId, StringComparison.Ordinal) ||
                !string.Equals(form["client_secret"], _clientSecret, StringComparison.Ordinal))
            {
                return JsonResponse(HttpStatusCode.Unauthorized, "{\"error\":\"invalid_client\"}");
            }

            if (string.Equals(grantType, "authorization_code", StringComparison.Ordinal))
            {
                return HandleAuthorizationCodeGrant(form);
            }

            if (string.Equals(grantType, "refresh_token", StringComparison.Ordinal))
            {
                if (RefreshLatency > TimeSpan.Zero)
                {
                    await Task.Delay(RefreshLatency, cancellationToken);
                }

                return HandleRefreshTokenGrant(form);
            }

            return JsonResponse(HttpStatusCode.BadRequest, "{\"error\":\"unsupported_grant_type\"}");
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private HttpResponseMessage HandleAuthorizationCodeGrant(System.Collections.Specialized.NameValueCollection form)
    {
        string? code = form["code"];
        string? codeVerifier = form["code_verifier"];

        if (string.IsNullOrEmpty(code) || !_codes.TryRemove(code, out AuthCodeRecord? record))
        {
            return JsonResponse(HttpStatusCode.BadRequest, "{\"error\":\"invalid_grant\"}");
        }

        if (string.IsNullOrEmpty(codeVerifier))
        {
            return JsonResponse(HttpStatusCode.BadRequest, "{\"error\":\"invalid_grant\",\"error_description\":\"Missing PKCE verifier\"}");
        }

        byte[] challengeBytes = SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier));
        string computedChallenge = WebEncoders.Base64UrlEncode(challengeBytes);
        if (!string.Equals(computedChallenge, record.CodeChallenge, StringComparison.Ordinal))
        {
            return JsonResponse(HttpStatusCode.BadRequest, "{\"error\":\"invalid_grant\",\"error_description\":\"Invalid PKCE verifier\"}");
        }

        return IssueTokenPair(record);
    }

    private HttpResponseMessage HandleRefreshTokenGrant(System.Collections.Specialized.NameValueCollection form)
    {
        Interlocked.Increment(ref _refreshCallCount);
        string? refreshToken = form["refresh_token"];
        if (string.IsNullOrEmpty(refreshToken))
        {
            return JsonResponse(HttpStatusCode.BadRequest, "{\"error\":\"invalid_grant\"}");
        }

        if (_usedRefreshTokens.ContainsKey(refreshToken))
        {
            RefreshReuseDetections++;
            return JsonResponse(HttpStatusCode.BadRequest, "{\"error\":\"invalid_grant\",\"error_description\":\"Refresh token reused\"}");
        }

        if (!_refreshTokens.TryRemove(refreshToken, out RefreshRecord? record))
        {
            return JsonResponse(HttpStatusCode.BadRequest, "{\"error\":\"invalid_grant\"}");
        }

        _usedRefreshTokens[refreshToken] = true;
        return IssueTokenPair(record.Source);
    }

    private HttpResponseMessage IssueTokenPair(AuthCodeRecord record)
    {
        int seq = Interlocked.Increment(ref _tokenSequence);
        DateTimeOffset now = _clock.GetUtcNow();
        DateTimeOffset expires = now.AddSeconds(record.AccessTokenLifespanSeconds);

        List<Claim> idClaims =
        [
            new(JwtRegisteredClaimNames.Sub, record.Subject),
            new(JwtRegisteredClaimNames.Email, record.Email),
            new("name", record.Name),
            new("sid", record.OidcSid),
            new("acr", record.Acr),
            new(JwtRegisteredClaimNames.Iat, now.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture), ClaimValueTypes.Integer64),
            new(JwtRegisteredClaimNames.AuthTime, now.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture), ClaimValueTypes.Integer64),
            new(JwtRegisteredClaimNames.Nonce, record.Nonce),
        ];

        foreach (string role in record.Roles)
        {
            idClaims.Add(new Claim("roles", role));
        }

        List<Claim> accessClaims =
        [
            new(JwtRegisteredClaimNames.Sub, record.Subject),
            new("sid", record.OidcSid),
            new("acr", record.Acr),
            new("seq", seq.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        ];

        string idToken = WriteJwt(idClaims, _clientId, now, expires);
        string accessToken = WriteJwt(accessClaims, "orbit-api", now, expires);
        string refreshToken = $"rt-secret-{seq}-{Guid.NewGuid():N}";

        _refreshTokens[refreshToken] = new RefreshRecord(record);
        LastIssuedIdToken = idToken;
        LastIssuedAccessToken = accessToken;
        LastIssuedRefreshToken = refreshToken;

        string payload = JsonSerializer.Serialize(new
        {
            access_token = accessToken,
            refresh_token = refreshToken,
            id_token = idToken,
            token_type = "Bearer",
            expires_in = record.AccessTokenLifespanSeconds,
        });

        return JsonResponse(HttpStatusCode.OK, payload);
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

    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, string json)
    {
        return new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
    }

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
        string[] Roles,
        int AccessTokenLifespanSeconds);

    private sealed record RefreshRecord(AuthCodeRecord Source);
}
