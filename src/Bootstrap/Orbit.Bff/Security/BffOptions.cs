namespace Orbit.Bff.Security;

internal sealed class BffOptions
{
    public const string SectionName = "Bff";

    public BffOidcOptions Oidc { get; set; } = new();

    public BffSecurityOptions Security { get; set; } = new();

    public BffSessionOptions Session { get; set; } = new();

    public BffBackchannelLogoutOptions BackchannelLogout { get; set; } = new();

    public BffSecurityIncidentCallbackOptions SecurityIncidentCallback { get; set; } = new();

    public BffRateLimitOptions RateLimiting { get; set; } = new();

    public BffImpersonationOptions Impersonation { get; set; } = new();
}

internal sealed class BffOidcOptions
{
    public string Authority { get; set; } = "http://localhost:8080/realms/orbit";

    public string ClientId { get; set; } = "orbit-bff";

    public string ClientSecret { get; set; } = string.Empty;

    public bool RequireHttpsMetadata { get; set; } = true;

    public string Scope { get; set; } = "openid profile email";
}

internal sealed class BffSecurityOptions
{
    public string CsrfHeaderName { get; set; } = "X-CSRF";

    public string CsrfHeaderValue { get; set; } = "1";

    public int HstsMaxAgeSeconds { get; set; } = 31_536_000;

    public IList<string> AllowedOrigins { get; } = [];
}

internal sealed class BffSessionOptions
{
    public string CookieName { get; set; } = "__Host-orbit.sid";

    public int IdleTimeoutMinutes { get; set; } = 30;

    public int MaxLifetimeHours { get; set; } = 12;

    public int RefreshBeforeExpirySeconds { get; set; } = 60;

    public int RefreshLockSeconds { get; set; } = 10;

    public string KeyPrefix { get; set; } = "orbit:bff";

    public string RevokedSidKeyPrefix { get; set; } = "orbit:revoked:sid";
}

internal sealed class BffBackchannelLogoutOptions
{
    public string DownstreamPath { get; set; } = "/api/v1/identity/backchannel-logout";

    public bool ForwardToDownstream { get; set; } = true;
}

internal sealed class BffSecurityIncidentCallbackOptions
{
    public bool Enabled { get; set; } = true;

    public string DownstreamPath { get; set; } = "/api/v1/identity/webhooks/keycloak";

    public string SigningSecret { get; set; } = string.Empty;

    public string SignatureHeader { get; set; } = "X-Keycloak-Signature";

    public string TimestampHeader { get; set; } = "X-Keycloak-Timestamp";
}

internal sealed class BffRateLimitOptions
{
    public bool Enabled { get; set; } = true;

    public string KeyPrefix { get; set; } = "orbit:bff:rl";

    public bool FailClosedOnStoreError { get; set; }

    public BffRateLimitPolicyOptions Login { get; set; } = new() { PermitLimit = 20, WindowSeconds = 60 };

    public BffRateLimitPolicyOptions Otp { get; set; } = new() { PermitLimit = 5, WindowSeconds = 300 };

    public BffRateLimitPolicyOptions Checkout { get; set; } = new() { PermitLimit = 10, WindowSeconds = 60 };
}

internal sealed class BffRateLimitPolicyOptions
{
    public int PermitLimit { get; set; } = 10;

    public int WindowSeconds { get; set; } = 60;
}

internal sealed class BffImpersonationOptions
{
    public string SigningSecret { get; set; } = string.Empty;

    public int DefaultDurationMinutes { get; set; } = 15;

    public int MaxDurationMinutes { get; set; } = 30;

    public string AuditStreamKey { get; set; } = "orbit:audit:impersonation";

    public string StartDownstreamPath { get; set; } = "/api/v1/identity/impersonation/start";

    public string StopDownstreamPath { get; set; } = "/api/v1/identity/impersonation/stop";
}
