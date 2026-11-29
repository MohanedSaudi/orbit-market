using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Identity;

public sealed class KeycloakRealmFixture : IAsyncLifetime
{
    public const string RealmName = "orbit";
    public const string AdminUsername = "admin";
    public const string AdminPassword = "admin";
    private const string BffClientSecret = "orbit-bff-dev-secret";

    private readonly IContainer _container;

    public KeycloakRealmFixture()
    {
        var realmFilePath = FindRealmFilePath();

        _container = new ContainerBuilder("quay.io/keycloak/keycloak:26.0")
            .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", AdminUsername)
            .WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", AdminPassword)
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

    public string BaseUrl { get; private set; } = string.Empty;

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync(TestContext.Current.CancellationToken);
        var hostPort = _container.GetMappedPublicPort(8080);
        BaseUrl = $"http://{_container.Hostname}:{hostPort}";
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    public Task<(string Stdout, string Stderr)> GetLogsAsync(CancellationToken ct) =>
        _container.GetLogsAsync(timestampsEnabled: false, ct: ct);

    private static string FindRealmFilePath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "infra", "keycloak", "orbit-realm.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "infra", "keycloak", "orbit-realm.json"));
    }
}

[Trait("Category", "Integration")]
public sealed partial class KeycloakRealmImportSmokeTest(KeycloakRealmFixture fixture)
    : IClassFixture<KeycloakRealmFixture>
{
    private const string RealmName = KeycloakRealmFixture.RealmName;
    private const string BffClientId = "orbit-bff";
    private const string BffRedirectUri = "http://localhost:5000/signin-oidc";

    [Fact]
    public async Task DiscoveryEndpoint_AdvertisesPkceS256_AcrValues_AndBackchannelLogout()
    {
        var ct = TestContext.Current.CancellationToken;
        using var http = new HttpClient { BaseAddress = new Uri(fixture.BaseUrl) };

        using var response = await http.GetAsync($"/realms/{RealmName}/.well-known/openid-configuration", ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        var codeChallengeMethods = root.GetProperty("code_challenge_methods_supported")
            .EnumerateArray()
            .Select(e => e.GetString())
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("S256", codeChallengeMethods);

        var acrValuesSupported = root.GetProperty("acr_values_supported")
            .EnumerateArray()
            .Select(e => e.GetString())
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("1", acrValuesSupported);
        Assert.Contains("2", acrValuesSupported);

        Assert.True(root.GetProperty("backchannel_logout_supported").GetBoolean());
        Assert.True(root.GetProperty("backchannel_logout_session_supported").GetBoolean());
    }

    [Fact]
    public async Task ImportedRealm_ConfiguresExpectedRoles_SecuritySettings_AndEvents()
    {
        var ct = TestContext.Current.CancellationToken;
        using var adminHttp = await CreateAuthenticatedAdminClientAsync(ct);

        using var rolesResp = await adminHttp.GetAsync($"/admin/realms/{RealmName}/roles", ct);
        Assert.Equal(HttpStatusCode.OK, rolesResp.StatusCode);
        using var rolesDoc = JsonDocument.Parse(await rolesResp.Content.ReadAsStringAsync(ct));
        var roleNames = rolesDoc.RootElement.EnumerateArray()
            .Select(r => r.GetProperty("name").GetString())
            .ToHashSet(StringComparer.Ordinal);

        string[] expectedRoles = ["Buyer", "VendorOwner", "VendorStaff", "Admin", "Support", "Finance"];
        foreach (var role in expectedRoles)
        {
            Assert.Contains(role, roleNames);
        }

        using var realmResp = await adminHttp.GetAsync($"/admin/realms/{RealmName}", ct);
        Assert.Equal(HttpStatusCode.OK, realmResp.StatusCode);
        using var realmDoc = JsonDocument.Parse(await realmResp.Content.ReadAsStringAsync(ct));
        var realm = realmDoc.RootElement;

        Assert.True(realm.GetProperty("verifyEmail").GetBoolean());
        Assert.True(realm.GetProperty("bruteForceProtected").GetBoolean());
        Assert.True(realm.GetProperty("revokeRefreshToken").GetBoolean());
        Assert.Equal(0, realm.GetProperty("refreshTokenMaxReuse").GetInt32());
        Assert.Equal(300, realm.GetProperty("accessTokenLifespan").GetInt32());
        Assert.True(realm.GetProperty("eventsEnabled").GetBoolean());
        Assert.True(realm.GetProperty("adminEventsEnabled").GetBoolean());

        var enabledEventTypes = realm.GetProperty("enabledEventTypes")
            .EnumerateArray()
            .Select(e => e.GetString())
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("REGISTER", enabledEventTypes);
        Assert.Contains("VERIFY_EMAIL", enabledEventTypes);
        Assert.Contains("UPDATE_PASSWORD", enabledEventTypes);
        Assert.Contains("UPDATE_TOTP", enabledEventTypes);
        Assert.Contains("LOGIN_ERROR", enabledEventTypes);
    }

    [Fact]
    public async Task ConfidentialBffLogin_EnforcesPkceS256_Issues5MinAccessToken_AndRevokesSessionOnRefreshTokenReuse()
    {
        var ct = TestContext.Current.CancellationToken;
        using var adminHttp = await CreateAuthenticatedAdminClientAsync(ct);
        var clientSecret = await EnsureTestUserAndReadBffSecretAsync(adminHttp, ct);

        // 1. Authorization request without PKCE S256 must be rejected (RFC 6749 error redirect)
        var noRedirectHandler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false
        };
        using var browserHttp = new HttpClient(noRedirectHandler) { BaseAddress = new Uri(fixture.BaseUrl) };

        var missingPkceUrl = $"/realms/{RealmName}/protocol/openid-connect/auth" +
                             $"?client_id={Uri.EscapeDataString(BffClientId)}" +
                             $"&response_type=code" +
                             $"&scope=openid" +
                             $"&redirect_uri={Uri.EscapeDataString(BffRedirectUri)}";

        using var missingPkceResp = await browserHttp.GetAsync(missingPkceUrl, ct);
        Assert.Equal(HttpStatusCode.Found, missingPkceResp.StatusCode);
        Assert.NotNull(missingPkceResp.Headers.Location);
        var missingPkceQuery = System.Web.HttpUtility.ParseQueryString(missingPkceResp.Headers.Location.Query);
        Assert.Equal("invalid_request", missingPkceQuery["error"]);
        Assert.Null(missingPkceQuery["code"]);

        var plainPkceUrl = missingPkceUrl + "&code_challenge=plain-challenge-value&code_challenge_method=plain";
        using var plainPkceResp = await browserHttp.GetAsync(plainPkceUrl, ct);
        Assert.Equal(HttpStatusCode.Found, plainPkceResp.StatusCode);
        Assert.NotNull(plainPkceResp.Headers.Location);
        var plainPkceQuery = System.Web.HttpUtility.ParseQueryString(plainPkceResp.Headers.Location.Query);
        Assert.Equal("invalid_request", plainPkceQuery["error"]);
        Assert.Null(plainPkceQuery["code"]);

        // 2. Authorization Code + PKCE (S256) login
        var codeVerifier = CreateCodeVerifier();
        var codeChallenge = CreateS256CodeChallenge(codeVerifier);

        var authUrl = $"/realms/{RealmName}/protocol/openid-connect/auth" +
                      $"?client_id={Uri.EscapeDataString(BffClientId)}" +
                      $"&response_type=code" +
                      $"&scope=openid" +
                      $"&redirect_uri={Uri.EscapeDataString(BffRedirectUri)}" +
                      $"&code_challenge={Uri.EscapeDataString(codeChallenge)}" +
                      $"&code_challenge_method=S256" +
                      $"&acr_values=1";

        using var authPageResp = await browserHttp.GetAsync(authUrl, ct);
        var html = await authPageResp.Content.ReadAsStringAsync(ct);
        if (authPageResp.StatusCode != HttpStatusCode.OK)
        {
            var (stdout, stderr) = await fixture.GetLogsAsync(ct);
            var errorTail = string.Join('\n', stdout.Split('\n').TakeLast(60));
            Assert.Fail($"Expected 200 OK from auth endpoint, got {(int)authPageResp.StatusCode} ({authPageResp.StatusCode}).\nStderr: {stderr}\nStdout last 60 lines:\n{errorTail}");
        }

        var actionMatch = FormActionRegex().Match(html);
        Assert.True(actionMatch.Success, "Could not find login form action URL in Keycloak HTML.");
        var actionUrl = WebUtility.HtmlDecode(actionMatch.Groups[1].Value);

        using var loginForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["username"] = "smoke-buyer@orbit.local",
            ["password"] = "OrbitTest!2026"
        });
        using var loginRequest = new HttpRequestMessage(HttpMethod.Post, actionUrl)
        {
            Content = loginForm
        };
        if (authPageResp.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            // Browsers treat http://localhost as trustworthy and send Secure cookies; .NET CookieContainer drops them on http://
            var cookiePairs = setCookies
                .Select(c => c.Split(';', 2)[0].Trim())
                .Where(pair => !string.IsNullOrEmpty(pair));
            loginRequest.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", cookiePairs));
        }

        using var loginResp = await browserHttp.SendAsync(loginRequest, ct);
        if (loginResp.StatusCode != HttpStatusCode.Found)
        {
            var loginBody = await loginResp.Content.ReadAsStringAsync(ct);
            var (stdout, stderr) = await fixture.GetLogsAsync(ct);
            var errorTail = string.Join('\n', stdout.Split('\n').TakeLast(60));
            Assert.Fail($"Expected 302 Found from login POST, got {(int)loginResp.StatusCode} ({loginResp.StatusCode}).\nBody: {loginBody}\nStderr: {stderr}\nStdout last 60 lines:\n{errorTail}");
        }

        var location = loginResp.Headers.Location;
        Assert.NotNull(location);
        var query = System.Web.HttpUtility.ParseQueryString(location.Query);
        var authCode = query["code"];
        Assert.False(string.IsNullOrWhiteSpace(authCode));

        // 3. Exchange authorization code at token endpoint (confidential client + code_verifier)
        using var tokenHttp = new HttpClient { BaseAddress = new Uri(fixture.BaseUrl) };
        using var tokenResp = await PostFormAsync(tokenHttp, $"/realms/{RealmName}/protocol/openid-connect/token", new()
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = BffClientId,
            ["client_secret"] = clientSecret,
            ["code"] = authCode!,
            ["redirect_uri"] = BffRedirectUri,
            ["code_verifier"] = codeVerifier
        }, ct);

        Assert.Equal(HttpStatusCode.OK, tokenResp.StatusCode);
        using var tokenDoc = JsonDocument.Parse(await tokenResp.Content.ReadAsStringAsync(ct));
        var accessToken = tokenDoc.RootElement.GetProperty("access_token").GetString()!;
        var refreshToken1 = tokenDoc.RootElement.GetProperty("refresh_token").GetString()!;
        var expiresIn = tokenDoc.RootElement.GetProperty("expires_in").GetInt32();

        Assert.InRange(expiresIn, 295, 300);
        var jwtPayload = DecodeJwtPayload(accessToken);
        var iat = jwtPayload.GetProperty("iat").GetInt64();
        var exp = jwtPayload.GetProperty("exp").GetInt64();
        Assert.Equal(300, exp - iat);
        Assert.Equal("1", jwtPayload.GetProperty("acr").GetString());

        // 4. Refresh once -> rotates to refreshToken2
        using var refresh1Resp = await PostFormAsync(tokenHttp, $"/realms/{RealmName}/protocol/openid-connect/token", new()
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = BffClientId,
            ["client_secret"] = clientSecret,
            ["refresh_token"] = refreshToken1
        }, ct);
        Assert.Equal(HttpStatusCode.OK, refresh1Resp.StatusCode);
        using var refresh1Doc = JsonDocument.Parse(await refresh1Resp.Content.ReadAsStringAsync(ct));
        var refreshToken2 = refresh1Doc.RootElement.GetProperty("refresh_token").GetString()!;
        Assert.NotEqual(refreshToken1, refreshToken2);

        // 5. Re-presenting rotated refreshToken1 must fail and revoke the entire session
        using var reuseResp = await PostFormAsync(tokenHttp, $"/realms/{RealmName}/protocol/openid-connect/token", new()
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = BffClientId,
            ["client_secret"] = clientSecret,
            ["refresh_token"] = refreshToken1
        }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, reuseResp.StatusCode);

        // 6. Presenting refreshToken2 after reuse detection must also fail (whole session revoked)
        using var revokedResp = await PostFormAsync(tokenHttp, $"/realms/{RealmName}/protocol/openid-connect/token", new()
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = BffClientId,
            ["client_secret"] = clientSecret,
            ["refresh_token"] = refreshToken2
        }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, revokedResp.StatusCode);
    }

    private async Task<HttpClient> CreateAuthenticatedAdminClientAsync(CancellationToken ct)
    {
        var http = new HttpClient { BaseAddress = new Uri(fixture.BaseUrl) };
        using var tokenResp = await PostFormAsync(http, "/realms/master/protocol/openid-connect/token", new()
        {
            ["grant_type"] = "password",
            ["client_id"] = "admin-cli",
            ["username"] = KeycloakRealmFixture.AdminUsername,
            ["password"] = KeycloakRealmFixture.AdminPassword
        }, ct);
        Assert.Equal(HttpStatusCode.OK, tokenResp.StatusCode);

        using var doc = JsonDocument.Parse(await tokenResp.Content.ReadAsStringAsync(ct));
        var token = doc.RootElement.GetProperty("access_token").GetString();
        http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return http;
    }

    private static async Task<string> EnsureTestUserAndReadBffSecretAsync(HttpClient adminHttp, CancellationToken ct)
    {
        // Create a verified buyer user for the smoke test (no hardcoded test users in realm JSON)
        var userPayload = new
        {
            username = "smoke-buyer@orbit.local",
            email = "smoke-buyer@orbit.local",
            firstName = "Smoke",
            lastName = "Buyer",
            enabled = true,
            emailVerified = true,
            credentials = new[]
            {
                new { type = "password", value = "OrbitTest!2026", temporary = false }
            }
        };

        using var userContent = new StringContent(JsonSerializer.Serialize(userPayload), Encoding.UTF8, "application/json");
        using var createUserResp = await adminHttp.PostAsync($"/admin/realms/{RealmName}/users", userContent, ct);
        Assert.True(
            createUserResp.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict,
            $"Unexpected status creating smoke test user: {createUserResp.StatusCode}");

        // Read orbit-bff internal id and client secret
        using var clientsResp = await adminHttp.GetAsync($"/admin/realms/{RealmName}/clients?clientId={BffClientId}", ct);
        Assert.Equal(HttpStatusCode.OK, clientsResp.StatusCode);
        using var clientsDoc = JsonDocument.Parse(await clientsResp.Content.ReadAsStringAsync(ct));
        var clientUuid = clientsDoc.RootElement[0].GetProperty("id").GetString()!;

        using var secretResp = await adminHttp.GetAsync($"/admin/realms/{RealmName}/clients/{clientUuid}/client-secret", ct);
        Assert.Equal(HttpStatusCode.OK, secretResp.StatusCode);
        using var secretDoc = JsonDocument.Parse(await secretResp.Content.ReadAsStringAsync(ct));
        return secretDoc.RootElement.GetProperty("value").GetString()!;
    }

    private static Task<HttpResponseMessage> PostFormAsync(HttpClient http, string path, Dictionary<string, string> form, CancellationToken ct)
    {
        var content = new FormUrlEncodedContent(form);
        return http.PostAsync(path, content, ct);
    }

    private static string CreateCodeVerifier()
    {
        Span<byte> bytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(bytes);
        return Base64UrlEncode(bytes);
    }

    private static string CreateS256CodeChallenge(string verifier)
    {
        var hash = SHA256.HashData(Encoding.ASCII.GetBytes(verifier));
        return Base64UrlEncode(hash);
    }

    private static string Base64UrlEncode(ReadOnlySpan<byte> bytes)
    {
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static JsonElement DecodeJwtPayload(string jwt)
    {
        var parts = jwt.Split('.');
        Assert.Equal(3, parts.Length);
        var payload = parts[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
        var json = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    [GeneratedRegex("""<form[^>]*action="([^"]+)"[^>]*>""", RegexOptions.IgnoreCase)]
    private static partial Regex FormActionRegex();
}
