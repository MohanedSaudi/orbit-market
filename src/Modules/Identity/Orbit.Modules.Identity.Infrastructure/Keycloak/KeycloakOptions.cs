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
}
