using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.UserProfiles;

namespace Orbit.Modules.Identity.Infrastructure.Keycloak;

internal sealed partial class KeycloakAdminClient(
    HttpClient httpClient,
    IOptions<KeycloakOptions> options,
    ILogger<KeycloakAdminClient> logger) : IKeycloakUserProvisioner
{
    public async Task<Result<string>> CreateUnverifiedUserAsync(
        string email,
        string password,
        string? displayName,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        KeycloakOptions cfg = options.Value;
        if (string.IsNullOrWhiteSpace(cfg.BaseUrl) ||
            string.IsNullOrWhiteSpace(cfg.Realm) ||
            string.IsNullOrWhiteSpace(cfg.AdminClientId) ||
            string.IsNullOrWhiteSpace(cfg.AdminClientSecret))
        {
            LogProvisioningMisconfigured(logger);
            return UserProfileApplicationErrors.KeycloakProvisioningFailed;
        }

        string? accessToken = await AcquireAdminAccessTokenAsync(cfg, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(accessToken))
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

        using HttpRequestMessage request = new(HttpMethod.Post, createUri)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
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

    private async Task<string?> AcquireAdminAccessTokenAsync(KeycloakOptions cfg, CancellationToken cancellationToken)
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
        using JsonDocument doc = JsonDocument.Parse(body);
        return doc.RootElement.TryGetProperty("access_token", out JsonElement tokenEl)
            ? tokenEl.GetString()
            : null;
    }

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

    [LoggerMessage(EventId = 4201, Level = LogLevel.Error, Message = "Keycloak admin client configuration is incomplete.")]
    private static partial void LogProvisioningMisconfigured(ILogger logger);

    [LoggerMessage(EventId = 4202, Level = LogLevel.Error, Message = "Keycloak admin token acquisition failed with HTTP {StatusCode}.")]
    private static partial void LogTokenAcquisitionFailed(ILogger logger, int statusCode);

    [LoggerMessage(EventId = 4203, Level = LogLevel.Error, Message = "Keycloak user provisioning failed with HTTP {StatusCode}.")]
    private static partial void LogProvisioningHttpFailure(ILogger logger, int statusCode);

    [LoggerMessage(EventId = 4204, Level = LogLevel.Error, Message = "Keycloak user creation response did not include a valid Location header.")]
    private static partial void LogMissingLocationHeader(ILogger logger);
}
