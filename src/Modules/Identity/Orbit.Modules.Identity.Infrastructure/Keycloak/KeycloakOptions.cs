namespace Orbit.Modules.Identity.Infrastructure.Keycloak;

internal sealed class KeycloakOptions
{
    public const string SectionName = "Identity:Keycloak";

    public string BaseUrl { get; set; } = string.Empty;

    public string Realm { get; set; } = "orbit";

    public string AdminClientId { get; set; } = string.Empty;

    public string AdminClientSecret { get; set; } = string.Empty;

    public string WebhookSigningSecret { get; set; } = string.Empty;

    public string WebhookSignatureHeader { get; set; } = "X-Keycloak-Signature";

    public string WebhookTimestampHeader { get; set; } = "X-Keycloak-Timestamp";

    public TimeSpan WebhookMaxSkew { get; set; } = TimeSpan.FromMinutes(5);

    public TimeSpan AdminRequestTimeout { get; set; } = TimeSpan.FromSeconds(10);

    public int AdminRetryCount { get; set; } = 3;

    public TimeSpan AdminRetryBaseDelay { get; set; } = TimeSpan.FromMilliseconds(200);

    public TimeSpan TokenExpirySafetyBuffer { get; set; } = TimeSpan.FromSeconds(30);

    public IList<string> BackChannelLogoutAudiences { get; set; } = ["orbit-bff"];

    public bool RequireHttpsMetadata { get; set; } = true;

    public TimeSpan BackChannelLogoutClockSkew { get; set; } = TimeSpan.FromMinutes(2);
}
