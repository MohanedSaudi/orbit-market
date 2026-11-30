using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

using Orbit.Bff.Observability;
using Orbit.Bff.Security;
using Orbit.Bff.Sessions;

namespace Orbit.Bff.Authentication;

internal readonly record struct BffAccessTokenResult(string? AccessToken, bool IsRevoked)
{
    public static BffAccessTokenResult None() => new(null, false);

    public static BffAccessTokenResult Valid(string accessToken) => new(accessToken, false);

    public static BffAccessTokenResult Revoked() => new(null, true);
}

internal sealed class BffTokenRefreshService(
    RedisTicketStore ticketStore,
    IBffSessionBackend sessionBackend,
    IHttpClientFactory httpClientFactory,
    IOptionsMonitor<OpenIdConnectOptions> oidcOptionsMonitor,
    IOptions<BffOptions> bffOptions,
    IConfiguration configuration,
    TimeProvider clock,
    ILogger<BffTokenRefreshService> logger)
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _sessionGates = new(StringComparer.Ordinal);
    private readonly BffOptions _bff = bffOptions.Value;

    public async Task<BffAccessTokenResult> GetValidAccessTokenAsync(
        string sessionKey,
        AuthenticationTicket currentTicket,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        ArgumentNullException.ThrowIfNull(currentTicket);

        string? currentAccessToken = currentTicket.Properties.GetTokenValue("access_token");
        if (string.IsNullOrWhiteSpace(currentAccessToken))
        {
            return BffAccessTokenResult.None();
        }

        if (!NeedsRefresh(currentTicket))
        {
            return BffAccessTokenResult.Valid(currentAccessToken);
        }

        string? currentRefreshToken = currentTicket.Properties.GetTokenValue("refresh_token");
        if (string.IsNullOrWhiteSpace(currentRefreshToken))
        {
            return BffAccessTokenResult.Revoked();
        }

        SemaphoreSlim localGate = _sessionGates.GetOrAdd(sessionKey, static _ => new SemaphoreSlim(1, 1));
        await localGate.WaitAsync(cancellationToken);
        try
        {
            return await RefreshUnderDistributedLockAsync(sessionKey, cancellationToken);
        }
        finally
        {
            localGate.Release();
        }
    }

    private async Task<BffAccessTokenResult> RefreshUnderDistributedLockAsync(
        string sessionKey,
        CancellationToken cancellationToken)
    {
        TimeSpan lockTtl = TimeSpan.FromSeconds(_bff.Session.RefreshLockSeconds);
        IAsyncDisposable? distributedLock = await AcquireDistributedLockWithRetryAsync(sessionKey, lockTtl, cancellationToken);
        try
        {
            AuthenticationTicket? latestTicket = await ticketStore.RetrieveAsync(sessionKey, cancellationToken);
            if (latestTicket is null)
            {
                return BffAccessTokenResult.Revoked();
            }

            string? latestAccessToken = latestTicket.Properties.GetTokenValue("access_token");
            if (!string.IsNullOrWhiteSpace(latestAccessToken) && !NeedsRefresh(latestTicket))
            {
                return BffAccessTokenResult.Valid(latestAccessToken);
            }

            string? refreshToken = latestTicket.Properties.GetTokenValue("refresh_token");
            if (string.IsNullOrWhiteSpace(refreshToken))
            {
                return BffAccessTokenResult.Revoked();
            }

            return await ExecuteTokenRefreshAsync(sessionKey, latestTicket, refreshToken, cancellationToken);
        }
        finally
        {
            if (distributedLock is not null)
            {
                await distributedLock.DisposeAsync();
            }
        }
    }

    private async Task<IAsyncDisposable?> AcquireDistributedLockWithRetryAsync(
        string sessionKey,
        TimeSpan lockTtl,
        CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            IAsyncDisposable? acquired = await sessionBackend.TryAcquireRefreshLockAsync(sessionKey, lockTtl, cancellationToken);
            if (acquired is not null)
            {
                return acquired;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
        }

        return null;
    }

    private async Task<BffAccessTokenResult> ExecuteTokenRefreshAsync(
        string sessionKey,
        AuthenticationTicket ticket,
        string refreshToken,
        CancellationToken cancellationToken)
    {
        using Activity? activity = BffTelemetry.ActivitySource.StartActivity("Bff.TokenRefresh");

        OpenIdConnectOptions oidcOptions = oidcOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme);
        OpenIdConnectConfiguration config = await oidcOptions.ConfigurationManager!.GetConfigurationAsync(cancellationToken);

        Dictionary<string, string> form = new(StringComparer.Ordinal)
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = _bff.Oidc.ClientId,
            ["client_secret"] = _bff.Oidc.ClientSecret,
            ["refresh_token"] = refreshToken,
        };

        using HttpClient client = httpClientFactory.CreateClient("BffOidcToken");
        using FormUrlEncodedContent content = new(form);
        using HttpResponseMessage response = await client.PostAsync(new Uri(config.TokenEndpoint), content, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            BffTelemetry.TokenRefreshFailure.Add(1);
            BffLog.TokenRefreshFailed(logger, (int)response.StatusCode);

            string? errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
            (string? oauthError, string? errorDescription) = ParseOAuthError(errorBody);

            if (string.Equals(oauthError, "invalid_grant", StringComparison.OrdinalIgnoreCase))
            {
                string? oidcSid = ticket.Principal.FindFirst("sid")?.Value;
                string? subjectId = ticket.Principal.FindFirst("sub")?.Value;

                BffTelemetry.RefreshTokenReuseDetected.Add(1);
                BffLog.RefreshTokenReuseDetected(logger, oidcSid ?? "<none>");

                await ticketStore.RevokeSessionAsync(sessionKey, oidcSid, cancellationToken);
                await NotifySecurityIncidentAsync(subjectId, oidcSid, oauthError!, errorDescription, cancellationToken);
            }
            else
            {
                await ticketStore.RemoveAsync(sessionKey, cancellationToken);
            }

            return BffAccessTokenResult.Revoked();
        }

        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using JsonDocument payload = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        JsonElement root = payload.RootElement;

        string? newAccessToken = root.TryGetProperty("access_token", out JsonElement atElement) ? atElement.GetString() : null;
        if (string.IsNullOrWhiteSpace(newAccessToken))
        {
            BffTelemetry.TokenRefreshFailure.Add(1);
            await ticketStore.RemoveAsync(sessionKey, cancellationToken);
            return BffAccessTokenResult.Revoked();
        }

        string newRefreshToken = root.TryGetProperty("refresh_token", out JsonElement rtElement) &&
                                 !string.IsNullOrWhiteSpace(rtElement.GetString())
            ? rtElement.GetString()!
            : refreshToken;

        int expiresInSeconds = root.TryGetProperty("expires_in", out JsonElement expElement) && expElement.TryGetInt32(out int parsedExp)
            ? parsedExp
            : 300;

        DateTimeOffset newExpiresAt = clock.GetUtcNow().AddSeconds(expiresInSeconds);

        ticket.Properties.UpdateTokenValue("access_token", newAccessToken);
        ticket.Properties.UpdateTokenValue("refresh_token", newRefreshToken);
        ticket.Properties.UpdateTokenValue("expires_at", newExpiresAt.ToString("o", CultureInfo.InvariantCulture));

        if (root.TryGetProperty("id_token", out JsonElement idElement) &&
            !string.IsNullOrWhiteSpace(idElement.GetString()))
        {
            ticket.Properties.UpdateTokenValue("id_token", idElement.GetString()!);
        }

        await ticketStore.RenewAsync(sessionKey, ticket, cancellationToken);
        BffTelemetry.TokenRefreshSuccess.Add(1);
        BffLog.TokenRefreshed(logger);
        return BffAccessTokenResult.Valid(newAccessToken);
    }

    private bool NeedsRefresh(AuthenticationTicket ticket)
    {
        string? expiresAtRaw = ticket.Properties.GetTokenValue("expires_at");
        if (string.IsNullOrWhiteSpace(expiresAtRaw) ||
            !DateTimeOffset.TryParse(expiresAtRaw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset expiresAt))
        {
            return false;
        }

        TimeSpan leadTime = TimeSpan.FromSeconds(_bff.Session.RefreshBeforeExpirySeconds);
        return expiresAt <= clock.GetUtcNow().Add(leadTime);
    }

    private async Task NotifySecurityIncidentAsync(
        string? subjectId,
        string? oidcSid,
        string oauthError,
        string? errorDescription,
        CancellationToken cancellationToken)
    {
        BffSecurityIncidentCallbackOptions callback = _bff.SecurityIncidentCallback;
        if (!callback.Enabled ||
            string.IsNullOrWhiteSpace(subjectId) ||
            string.IsNullOrWhiteSpace(callback.SigningSecret))
        {
            return;
        }

        string? apiBase = configuration["ReverseProxy:Clusters:orbit-api:Destinations:default:Address"];
        if (string.IsNullOrWhiteSpace(apiBase))
        {
            return;
        }

        DateTimeOffset now = clock.GetUtcNow();
        string rawBody = JsonSerializer.Serialize(new
        {
            id = Guid.CreateVersion7(now).ToString("D"),
            type = "REFRESH_TOKEN_ERROR",
            time = now.ToUnixTimeMilliseconds(),
            userId = subjectId,
            sessionId = oidcSid,
            error = oauthError,
            details = new
            {
                reason = string.IsNullOrWhiteSpace(errorDescription)
                    ? "Refresh token reuse detected by BFF during token rotation."
                    : errorDescription,
            },
        });

        string timestamp = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        byte[] keyBytes = Encoding.UTF8.GetBytes(callback.SigningSecret);
        byte[] payloadBytes = Encoding.UTF8.GetBytes($"{timestamp}.{rawBody}");
        string signature = $"sha256={Convert.ToHexStringLower(HMACSHA256.HashData(keyBytes, payloadBytes))}";

        Uri targetUri = new(new Uri(apiBase.TrimEnd('/') + "/"), callback.DownstreamPath.TrimStart('/'));
        using HttpClient client = httpClientFactory.CreateClient("OrbitApiBackchannel");
        using HttpRequestMessage request = new(HttpMethod.Post, targetUri)
        {
            Content = new StringContent(rawBody, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add(callback.SignatureHeader, signature);
        request.Headers.Add(callback.TimestampHeader, timestamp);

        try
        {
            using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                BffLog.SecurityIncidentCallbackFailed(logger, (int)response.StatusCode);
            }
        }
        catch (HttpRequestException)
        {
            BffLog.SecurityIncidentCallbackFailed(logger, 0);
        }
    }

    private static (string? Error, string? Description) ParseOAuthError(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return (null, null);
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (null, null);
            }

            string? error = root.TryGetProperty("error", out JsonElement errorElement) && errorElement.ValueKind == JsonValueKind.String
                ? errorElement.GetString()
                : null;
            string? description = root.TryGetProperty("error_description", out JsonElement descElement) && descElement.ValueKind == JsonValueKind.String
                ? descElement.GetString()
                : null;

            return (error, description);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }
}
