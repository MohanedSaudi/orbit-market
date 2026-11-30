using System.Security.Claims;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Application.Sessions;

namespace Orbit.Modules.Identity.Infrastructure.Keycloak;

internal sealed class BackChannelLogoutTokenValidator(
    IOptions<KeycloakOptions> options,
    IHttpClientFactory httpClientFactory,
    TimeProvider timeProvider,
    ILogger<BackChannelLogoutTokenValidator> logger) : IBackChannelLogoutTokenValidator
{
    public const string HttpClientName = "OrbitIdentityBackchannelOidc";
    private const string BackChannelLogoutEventKey = "http://schemas.openid.net/event/backchannel-logout";

    private readonly Lock _sync = new();
    private readonly JsonWebTokenHandler _tokenHandler = new();
    private ConfigurationManager<OpenIdConnectConfiguration>? _configurationManager;
    private string? _configuredMetadataAddress;

    public async Task<Result<BackChannelLogoutClaims>> ValidateAsync(
        string logoutToken,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(logoutToken))
        {
            return Reject("missing_logout_token");
        }

        KeycloakOptions cfg = options.Value;
        if (string.IsNullOrWhiteSpace(cfg.BaseUrl) ||
            string.IsNullOrWhiteSpace(cfg.Realm) ||
            cfg.BackChannelLogoutAudiences.Count == 0)
        {
            return Reject("misconfigured_oidc_validation");
        }

        OpenIdConnectConfiguration oidcConfig;
        try
        {
            string baseUrl = cfg.BaseUrl.TrimEnd('/');
            string metadataAddress = $"{baseUrl}/realms/{Uri.EscapeDataString(cfg.Realm)}/.well-known/openid-configuration";
            ConfigurationManager<OpenIdConnectConfiguration> manager;

            lock (_sync)
            {
                if (_configurationManager is null ||
                    !string.Equals(_configuredMetadataAddress, metadataAddress, StringComparison.Ordinal))
                {
                    HttpClient httpClient = httpClientFactory.CreateClient(HttpClientName);
                    HttpDocumentRetriever documentRetriever = new(httpClient)
                    {
                        RequireHttps = cfg.RequireHttpsMetadata,
                    };

                    _configuredMetadataAddress = metadataAddress;
                    _configurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                        metadataAddress,
                        new OpenIdConnectConfigurationRetriever(),
                        documentRetriever);
                }

                manager = _configurationManager;
            }

            oidcConfig = await manager.GetConfigurationAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Reject("oidc_discovery_failed");
        }

        TokenValidationParameters validationParameters = new()
        {
            ValidIssuer = oidcConfig.Issuer,
            ValidateIssuer = true,
            ValidAudiences = cfg.BackChannelLogoutAudiences,
            ValidateAudience = true,
            IssuerSigningKeys = oidcConfig.SigningKeys,
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            LifetimeValidator = (notBefore, expires, _, _) =>
            {
                DateTimeOffset now = timeProvider.GetUtcNow();
                TimeSpan skew = cfg.BackChannelLogoutClockSkew;
                bool validNotBefore = notBefore is null || notBefore.Value <= now.Add(skew).UtcDateTime;
                bool validExpires = expires is not null && expires.Value >= now.Subtract(skew).UtcDateTime;
                return validNotBefore && validExpires;
            },
        };

        TokenValidationResult validationResult = await _tokenHandler
            .ValidateTokenAsync(logoutToken, validationParameters)
            .ConfigureAwait(false);

        if (!validationResult.IsValid || validationResult.SecurityToken is not JsonWebToken jwt)
        {
            return Reject("invalid_signature_or_claims");
        }

        if (jwt.TryGetClaim("nonce", out _))
        {
            return Reject("forbidden_nonce_claim");
        }

        if (!jwt.TryGetClaim("events", out Claim? eventsClaim) || !HasBackChannelLogoutEvent(eventsClaim.Value))
        {
            return Reject("missing_backchannel_logout_event");
        }

        string? sid = jwt.TryGetClaim("sid", out Claim? sidClaim) ? sidClaim.Value : null;
        string? sub = jwt.TryGetClaim("sub", out Claim? subClaim) ? subClaim.Value : null;
        string? jti = jwt.TryGetClaim("jti", out Claim? jtiClaim) ? jtiClaim.Value : null;

        if (string.IsNullOrWhiteSpace(sid) && string.IsNullOrWhiteSpace(sub))
        {
            return Reject("missing_sid_and_sub");
        }

        return Result.Success(new BackChannelLogoutClaims(
            string.IsNullOrWhiteSpace(sub) ? null : sub.Trim(),
            string.IsNullOrWhiteSpace(sid) ? null : sid.Trim(),
            string.IsNullOrWhiteSpace(jti) ? null : jti.Trim()));
    }

    private static bool HasBackChannelLogoutEvent(string? eventsJson)
    {
        if (string.IsNullOrWhiteSpace(eventsJson))
        {
            return false;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(eventsJson);
            return doc.RootElement.ValueKind == JsonValueKind.Object &&
                   doc.RootElement.TryGetProperty(BackChannelLogoutEventKey, out _);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private Result<BackChannelLogoutClaims> Reject(string reason)
    {
        IdentityTelemetry.Revocations.Add(
            1,
            new KeyValuePair<string, object?>("source", "backchannel_logout"),
            new KeyValuePair<string, object?>("outcome", "rejected"),
            new KeyValuePair<string, object?>("reason", reason));
        IdentityLog.BackChannelLogoutRejected(logger, reason);
        return SessionApplicationErrors.InvalidLogoutToken;
    }
}
