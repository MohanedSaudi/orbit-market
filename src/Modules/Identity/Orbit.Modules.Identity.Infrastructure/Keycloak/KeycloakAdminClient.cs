using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Roles;
using Orbit.Modules.Identity.Application.Sessions;
using Orbit.Modules.Identity.Application.UserProfiles;

namespace Orbit.Modules.Identity.Infrastructure.Keycloak;

internal sealed partial class KeycloakAdminClient(
    HttpClient httpClient,
    IOptions<KeycloakOptions> options,
    TimeProvider timeProvider,
    KeycloakAdminTokenCache tokenCache,
    ILogger<KeycloakAdminClient> logger) : IKeycloakUserProvisioner
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public async Task<Result<string>> CreateUnverifiedUserAsync(
        string email,
        string password,
        string? displayName,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        if (!TryGetValidConfig(out KeycloakOptions cfg))
        {
            return UserProfileApplicationErrors.KeycloakProvisioningFailed;
        }

        (string? firstName, string? lastName) = SplitDisplayName(displayName);
        var payload = new
        {
            username = email,
            email,
            firstName,
            lastName,
            enabled = true,
            emailVerified = false,
            requiredActions = new[] { "VERIFY_EMAIL" },
            credentials = new[]
            {
                new
                {
                    type = "password",
                    value = password,
                    temporary = false
                }
            }
        };

        string baseUrl = cfg.BaseUrl.TrimEnd('/');
        Uri createUri = new($"{baseUrl}/admin/realms/{Uri.EscapeDataString(cfg.Realm)}/users");
        string json = JsonSerializer.Serialize(payload, SerializerOptions);

        using HttpResponseMessage? response = await SendAuthenticatedAsync(
            cfg,
            () => CreateJsonRequest(HttpMethod.Post, createUri, json),
            cancellationToken).ConfigureAwait(false);

        if (response is null)
        {
            return UserProfileApplicationErrors.KeycloakProvisioningFailed;
        }

        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            return Error.Conflict("Identity.Keycloak.EmailExists", "Account already exists in identity provider.");
        }

        if (response.StatusCode != HttpStatusCode.Created)
        {
            LogProvisioningHttpFailure(logger, (int)response.StatusCode);
            return UserProfileApplicationErrors.KeycloakProvisioningFailed;
        }

        string? subjectId = ExtractSubjectIdFromLocation(response.Headers.Location);
        if (string.IsNullOrWhiteSpace(subjectId))
        {
            LogMissingLocationHeader(logger);
            return UserProfileApplicationErrors.KeycloakProvisioningFailed;
        }

        return Result.Success(subjectId);
    }

    public Task<Result> GrantRealmRoleAsync(
        string keycloakSubjectId,
        string roleName,
        CancellationToken cancellationToken) =>
        ModifyRealmRoleMappingAsync(HttpMethod.Post, keycloakSubjectId, roleName, cancellationToken);

    public Task<Result> RevokeRealmRoleAsync(
        string keycloakSubjectId,
        string roleName,
        CancellationToken cancellationToken) =>
        ModifyRealmRoleMappingAsync(HttpMethod.Delete, keycloakSubjectId, roleName, cancellationToken);

    public async Task<Result> SetUserEnabledAsync(
        string keycloakSubjectId,
        bool enabled,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keycloakSubjectId);

        if (!TryGetValidConfig(out KeycloakOptions cfg))
        {
            return RoleApplicationErrors.KeycloakSyncFailed;
        }

        string baseUrl = cfg.BaseUrl.TrimEnd('/');
        Uri userUri = new($"{baseUrl}/admin/realms/{Uri.EscapeDataString(cfg.Realm)}/users/{Uri.EscapeDataString(keycloakSubjectId.Trim())}");
        string json = JsonSerializer.Serialize(new KeycloakUserEnabledPayload(enabled), SerializerOptions);

        using HttpResponseMessage? response = await SendAuthenticatedAsync(
            cfg,
            () => CreateJsonRequest(HttpMethod.Put, userUri, json),
            cancellationToken).ConfigureAwait(false);

        if (response is null)
        {
            return RoleApplicationErrors.KeycloakSyncFailed;
        }

        if (response.IsSuccessStatusCode)
        {
            return Result.Success();
        }

        return MapAdminFailure("set_user_enabled", response.StatusCode);
    }

    public async Task<Result> RevokeSessionAsync(
        string keycloakSessionId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keycloakSessionId);

        if (!TryGetValidConfig(out KeycloakOptions cfg))
        {
            return SessionApplicationErrors.KeycloakSessionRevocationFailed;
        }

        string baseUrl = cfg.BaseUrl.TrimEnd('/');
        Uri sessionUri = new($"{baseUrl}/admin/realms/{Uri.EscapeDataString(cfg.Realm)}/sessions/{Uri.EscapeDataString(keycloakSessionId.Trim())}");

        using HttpResponseMessage? response = await SendAuthenticatedAsync(
            cfg,
            () => new HttpRequestMessage(HttpMethod.Delete, sessionUri),
            cancellationToken).ConfigureAwait(false);

        if (response is null)
        {
            return SessionApplicationErrors.KeycloakSessionRevocationFailed;
        }

        if (response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.NotFound)
        {
            return Result.Success();
        }

        LogAdminHttpFailure(logger, "revoke_session", (int)response.StatusCode);
        return response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
            ? RoleApplicationErrors.KeycloakUnauthorized
            : SessionApplicationErrors.KeycloakSessionRevocationFailed;
    }

    public async Task<Result> LogoutUserAsync(
        string keycloakSubjectId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keycloakSubjectId);

        if (!TryGetValidConfig(out KeycloakOptions cfg))
        {
            return SessionApplicationErrors.KeycloakSessionRevocationFailed;
        }

        string baseUrl = cfg.BaseUrl.TrimEnd('/');
        Uri logoutUri = new($"{baseUrl}/admin/realms/{Uri.EscapeDataString(cfg.Realm)}/users/{Uri.EscapeDataString(keycloakSubjectId.Trim())}/logout");

        using HttpResponseMessage? response = await SendAuthenticatedAsync(
            cfg,
            () => new HttpRequestMessage(HttpMethod.Post, logoutUri),
            cancellationToken).ConfigureAwait(false);

        if (response is null)
        {
            return SessionApplicationErrors.KeycloakSessionRevocationFailed;
        }

        if (response.IsSuccessStatusCode)
        {
            return Result.Success();
        }

        return MapAdminFailure("logout_user", response.StatusCode);
    }

    private async Task<Result> ModifyRealmRoleMappingAsync(
        HttpMethod method,
        string keycloakSubjectId,
        string roleName,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keycloakSubjectId);
        ArgumentException.ThrowIfNullOrWhiteSpace(roleName);

        if (!TryGetValidConfig(out KeycloakOptions cfg))
        {
            return RoleApplicationErrors.KeycloakSyncFailed;
        }

        Result<KeycloakRoleRepresentation> roleResult = await GetRealmRoleAsync(cfg, roleName.Trim(), cancellationToken)
            .ConfigureAwait(false);
        if (roleResult.IsFailure)
        {
            return roleResult.Error;
        }

        string baseUrl = cfg.BaseUrl.TrimEnd('/');
        Uri mappingUri = new(
            $"{baseUrl}/admin/realms/{Uri.EscapeDataString(cfg.Realm)}/users/{Uri.EscapeDataString(keycloakSubjectId.Trim())}/role-mappings/realm");
        string json = JsonSerializer.Serialize(new[] { roleResult.Value }, SerializerOptions);

        using HttpResponseMessage? response = await SendAuthenticatedAsync(
            cfg,
            () => CreateJsonRequest(method, mappingUri, json),
            cancellationToken).ConfigureAwait(false);

        if (response is null)
        {
            return RoleApplicationErrors.KeycloakSyncFailed;
        }

        if (response.IsSuccessStatusCode)
        {
            return Result.Success();
        }

        return MapAdminFailure(method == HttpMethod.Post ? "grant_role" : "revoke_role", response.StatusCode);
    }

    private async Task<Result<KeycloakRoleRepresentation>> GetRealmRoleAsync(
        KeycloakOptions cfg,
        string roleName,
        CancellationToken cancellationToken)
    {
        string baseUrl = cfg.BaseUrl.TrimEnd('/');
        Uri roleUri = new($"{baseUrl}/admin/realms/{Uri.EscapeDataString(cfg.Realm)}/roles/{Uri.EscapeDataString(roleName)}");

        using HttpResponseMessage? response = await SendAuthenticatedAsync(
            cfg,
            () => new HttpRequestMessage(HttpMethod.Get, roleUri),
            cancellationToken).ConfigureAwait(false);

        if (response is null)
        {
            return RoleApplicationErrors.KeycloakSyncFailed;
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            LogRoleNotFound(logger, roleName);
            return RoleApplicationErrors.KeycloakRoleNotFound(roleName);
        }

        if (!response.IsSuccessStatusCode)
        {
            return MapAdminFailure("get_realm_role", response.StatusCode);
        }

        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        KeycloakRoleRepresentation? representation = JsonSerializer.Deserialize<KeycloakRoleRepresentation>(body, SerializerOptions);
        if (representation is null || string.IsNullOrWhiteSpace(representation.Id) || string.IsNullOrWhiteSpace(representation.Name))
        {
            LogInvalidRolePayload(logger, roleName);
            return RoleApplicationErrors.KeycloakSyncFailed;
        }

        return Result.Success(representation);
    }

    private async Task<HttpResponseMessage?> SendAuthenticatedAsync(
        KeycloakOptions cfg,
        Func<HttpRequestMessage> requestFactory,
        CancellationToken cancellationToken)
    {
        string? accessToken = await GetAccessTokenAsync(cfg, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return null;
        }

        HttpResponseMessage response = await SendOnceAsync(requestFactory, accessToken, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.Unauthorized)
        {
            return response;
        }

        // Token may have been revoked/rotated early; invalidate cache and retry once with a fresh token.
        response.Dispose();
        await tokenCache.InvalidateAsync(accessToken, cancellationToken).ConfigureAwait(false);

        string? refreshedToken = await GetAccessTokenAsync(cfg, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(refreshedToken))
        {
            return null;
        }

        return await SendOnceAsync(requestFactory, refreshedToken, cancellationToken).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendOnceAsync(
        Func<HttpRequestMessage> requestFactory,
        string accessToken,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = requestFactory();
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private Task<string?> GetAccessTokenAsync(KeycloakOptions cfg, CancellationToken cancellationToken) =>
        tokenCache.GetOrAcquireAsync(
            timeProvider,
            cfg.TokenExpirySafetyBuffer,
            ct => AcquireAdminAccessTokenAsync(cfg, ct),
            cancellationToken);

    private async Task<(string AccessToken, int ExpiresInSeconds)?> AcquireAdminAccessTokenAsync(
        KeycloakOptions cfg,
        CancellationToken cancellationToken)
    {
        string baseUrl = cfg.BaseUrl.TrimEnd('/');
        Uri tokenUri = new($"{baseUrl}/realms/{Uri.EscapeDataString(cfg.Realm)}/protocol/openid-connect/token");

        using FormUrlEncodedContent content = new(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = cfg.AdminClientId,
            ["client_secret"] = cfg.AdminClientSecret
        });

        using HttpResponseMessage response = await httpClient.PostAsync(tokenUri, content, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            LogTokenAcquisitionFailed(logger, (int)response.StatusCode);
            return null;
        }

        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        KeycloakTokenResponse? tokenResponse = JsonSerializer.Deserialize<KeycloakTokenResponse>(body, SerializerOptions);
        if (tokenResponse is null || string.IsNullOrWhiteSpace(tokenResponse.AccessToken))
        {
            LogTokenAcquisitionFailed(logger, (int)response.StatusCode);
            return null;
        }

        int expiresIn = tokenResponse.ExpiresIn > 0 ? tokenResponse.ExpiresIn : 0;
        return (tokenResponse.AccessToken, expiresIn);
    }

    private bool TryGetValidConfig(out KeycloakOptions cfg)
    {
        cfg = options.Value;
        if (string.IsNullOrWhiteSpace(cfg.BaseUrl) ||
            string.IsNullOrWhiteSpace(cfg.Realm) ||
            string.IsNullOrWhiteSpace(cfg.AdminClientId) ||
            string.IsNullOrWhiteSpace(cfg.AdminClientSecret))
        {
            LogProvisioningMisconfigured(logger);
            return false;
        }

        return true;
    }

    private Error MapAdminFailure(string operation, HttpStatusCode statusCode)
    {
        LogAdminHttpFailure(logger, operation, (int)statusCode);
        return statusCode switch
        {
            HttpStatusCode.NotFound => RoleApplicationErrors.KeycloakUserNotFound,
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => RoleApplicationErrors.KeycloakUnauthorized,
            _ => RoleApplicationErrors.KeycloakSyncFailed
        };
    }

    private static HttpRequestMessage CreateJsonRequest(HttpMethod method, Uri uri, string json) =>
        new(method, uri)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private static string? ExtractSubjectIdFromLocation(Uri? location)
    {
        if (location is null)
        {
            return null;
        }

        string path = location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString;
        string trimmed = path.TrimEnd('/');
        int lastSlash = trimmed.LastIndexOf('/');
        if (lastSlash < 0 || lastSlash == trimmed.Length - 1)
        {
            return null;
        }

        return trimmed[(lastSlash + 1)..];
    }

    private static (string? FirstName, string? LastName) SplitDisplayName(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return (null, null);
        }

        string trimmed = displayName.Trim();
        int spaceIndex = trimmed.IndexOf(' ', StringComparison.Ordinal);
        return spaceIndex < 0
            ? (trimmed, null)
            : (trimmed[..spaceIndex], trimmed[(spaceIndex + 1)..].Trim());
    }

    // Internal Keycloak wire DTOs: never exposed outside Infrastructure/Keycloak.
    private sealed record KeycloakTokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);

    private sealed record KeycloakRoleRepresentation(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("name")] string Name);

    private sealed record KeycloakUserEnabledPayload(
        [property: JsonPropertyName("enabled")] bool Enabled);

    [LoggerMessage(EventId = 4201, Level = LogLevel.Error, Message = "Keycloak admin client configuration is incomplete.")]
    private static partial void LogProvisioningMisconfigured(ILogger logger);

    [LoggerMessage(EventId = 4202, Level = LogLevel.Error, Message = "Keycloak admin token acquisition failed with HTTP {StatusCode}.")]
    private static partial void LogTokenAcquisitionFailed(ILogger logger, int statusCode);

    [LoggerMessage(EventId = 4203, Level = LogLevel.Error, Message = "Keycloak user provisioning failed with HTTP {StatusCode}.")]
    private static partial void LogProvisioningHttpFailure(ILogger logger, int statusCode);

    [LoggerMessage(EventId = 4204, Level = LogLevel.Error, Message = "Keycloak user creation response did not include a valid Location header.")]
    private static partial void LogMissingLocationHeader(ILogger logger);

    [LoggerMessage(EventId = 4205, Level = LogLevel.Error, Message = "Keycloak Admin API operation '{Operation}' failed with HTTP {StatusCode}.")]
    private static partial void LogAdminHttpFailure(ILogger logger, string operation, int statusCode);

    [LoggerMessage(EventId = 4206, Level = LogLevel.Warning, Message = "Keycloak realm role '{RoleName}' was not found.")]
    private static partial void LogRoleNotFound(ILogger logger, string roleName);

    [LoggerMessage(EventId = 4207, Level = LogLevel.Error, Message = "Keycloak realm role '{RoleName}' response payload was invalid.")]
    private static partial void LogInvalidRolePayload(ILogger logger, string roleName);
}
