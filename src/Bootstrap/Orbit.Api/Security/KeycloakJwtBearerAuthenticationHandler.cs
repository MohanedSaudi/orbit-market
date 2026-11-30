using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;

using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Orbit.Api.Security;

internal static class KeycloakJwtBearerDefaults
{
    public const string AuthenticationScheme = "Bearer";
    public const string HttpClientName = "OrbitApiKeycloakOidc";
}

internal sealed class KeycloakJwtBearerOptions : AuthenticationSchemeOptions
{
    public const string SectionName = "Identity:Keycloak";

    public string BaseUrl { get; set; } = string.Empty;

    public string Realm { get; set; } = "orbit";

    public bool RequireHttpsMetadata { get; set; } = true;

    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromMinutes(2);
}

internal sealed class KeycloakOidcConfigurationProvider(
    IHttpClientFactory httpClientFactory)
{
    private readonly Lock _sync = new();
    private ConfigurationManager<OpenIdConnectConfiguration>? _manager;
    private string? _metadataAddress;

    public Task<OpenIdConnectConfiguration> GetConfigurationAsync(
        KeycloakJwtBearerOptions options,
        CancellationToken cancellationToken)
    {
        string baseUrl = options.BaseUrl.TrimEnd('/');
        string metadataAddress = $"{baseUrl}/realms/{Uri.EscapeDataString(options.Realm)}/.well-known/openid-configuration";

        ConfigurationManager<OpenIdConnectConfiguration> manager;
        lock (_sync)
        {
            if (_manager is null || !string.Equals(_metadataAddress, metadataAddress, StringComparison.Ordinal))
            {
                HttpClient client = httpClientFactory.CreateClient(KeycloakJwtBearerDefaults.HttpClientName);
                HttpDocumentRetriever retriever = new(client)
                {
                    RequireHttps = options.RequireHttpsMetadata,
                };

                _metadataAddress = metadataAddress;
                _manager = new ConfigurationManager<OpenIdConnectConfiguration>(
                    metadataAddress,
                    new OpenIdConnectConfigurationRetriever(),
                    retriever);
            }

            manager = _manager;
        }

        return manager.GetConfigurationAsync(cancellationToken);
    }
}

internal sealed partial class KeycloakJwtBearerAuthenticationHandler(
    IOptionsMonitor<KeycloakJwtBearerOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    KeycloakOidcConfigurationProvider oidcConfigurationProvider,
    TimeProvider clock) : AuthenticationHandler<KeycloakJwtBearerOptions>(options, logger, encoder)
{
    private const string BearerPrefix = "Bearer ";
    private static readonly JsonWebTokenHandler TokenHandler = new() { MapInboundClaims = false };

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string? authorization = Request.Headers.Authorization.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(authorization) ||
            !authorization.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        string rawToken = authorization[BearerPrefix.Length..].Trim();
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return AuthenticateResult.Fail("Bearer token is empty.");
        }

        if (string.IsNullOrWhiteSpace(Options.BaseUrl) || string.IsNullOrWhiteSpace(Options.Realm))
        {
            LogMissingKeycloakConfig(Logger);
            return AuthenticateResult.Fail("Keycloak OIDC authentication is not configured.");
        }

        OpenIdConnectConfiguration oidcConfig;
        try
        {
            oidcConfig = await oidcConfigurationProvider
                .GetConfigurationAsync(Options, Context.RequestAborted)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogOidcDiscoveryFailed(Logger, ex);
            return AuthenticateResult.Fail("Failed to retrieve OIDC discovery metadata.");
        }

        TokenValidationParameters validationParameters = new()
        {
            ValidIssuer = oidcConfig.Issuer,
            ValidateIssuer = true,
            ValidateAudience = false,
            IssuerSigningKeys = oidcConfig.SigningKeys,
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            LifetimeValidator = (notBefore, expires, _, _) =>
            {
                DateTimeOffset now = clock.GetUtcNow();
                TimeSpan skew = Options.ClockSkew;
                bool validNotBefore = notBefore is null || notBefore.Value <= now.Add(skew).UtcDateTime;
                bool validExpires = expires is not null && expires.Value >= now.Subtract(skew).UtcDateTime;
                return validNotBefore && validExpires;
            },
        };

        TokenValidationResult result = await TokenHandler
            .ValidateTokenAsync(rawToken, validationParameters)
            .ConfigureAwait(false);

        if (!result.IsValid || result.SecurityToken is not JsonWebToken jwt)
        {
            LogTokenRejected(Logger, result.Exception?.GetType().Name ?? "invalid_token");
            return AuthenticateResult.Fail("Invalid bearer token.");
        }

        List<Claim> claims = [.. jwt.Claims];
        AppendRealmAccessRoles(jwt, claims);

        ClaimsIdentity identity = new(claims, Scheme.Name, nameType: "name", roleType: ClaimTypes.Role);
        ClaimsPrincipal principal = new(identity);
        AuthenticationTicket ticket = new(principal, Scheme.Name);
        return AuthenticateResult.Success(ticket);
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = KeycloakJwtBearerDefaults.AuthenticationScheme;
        return Task.CompletedTask;
    }

    private static void AppendRealmAccessRoles(JsonWebToken jwt, List<Claim> claims)
    {
        if (!jwt.TryGetClaim("realm_access", out Claim? realmAccessClaim) ||
            string.IsNullOrWhiteSpace(realmAccessClaim.Value))
        {
            return;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(realmAccessClaim.Value);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("roles", out JsonElement rolesElement) ||
                rolesElement.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (JsonElement roleElement in rolesElement.EnumerateArray())
            {
                if (roleElement.ValueKind == JsonValueKind.String)
                {
                    string? role = roleElement.GetString();
                    if (!string.IsNullOrWhiteSpace(role))
                    {
                        claims.Add(new Claim(ClaimTypes.Role, role));
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Ignore malformed optional realm_access JSON; core JWT validation already succeeded.
        }
    }

    [LoggerMessage(
        EventId = 5201,
        Level = LogLevel.Error,
        Message = "Keycloak JWT bearer authentication is missing Identity:Keycloak:BaseUrl or Realm configuration.")]
    private static partial void LogMissingKeycloakConfig(ILogger logger);

    [LoggerMessage(
        EventId = 5202,
        Level = LogLevel.Error,
        Message = "Failed to load Keycloak OIDC discovery metadata for bearer token validation.")]
    private static partial void LogOidcDiscoveryFailed(ILogger logger, Exception exception);

    [LoggerMessage(
        EventId = 5203,
        Level = LogLevel.Warning,
        Message = "Rejected bearer JWT during OIDC validation (reason={Reason}).")]
    private static partial void LogTokenRejected(ILogger logger, string reason);
}
