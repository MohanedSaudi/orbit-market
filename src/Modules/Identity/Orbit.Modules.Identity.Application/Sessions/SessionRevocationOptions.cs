namespace Orbit.Modules.Identity.Application.Sessions;

internal sealed class SessionRevocationOptions
{
    public const string SectionName = "Identity:SessionRevocation";

    /// <summary>Maximum access token lifetime (5 minutes per ADR/spec).</summary>
    public TimeSpan AccessTokenMaxLifetime { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Clock-skew and propagation buffer added to <see cref="AccessTokenMaxLifetime"/>.</summary>
    public TimeSpan RevocationBuffer { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>TTL for per-user not-before revocation entries (matches max SSO/refresh session lifetime).</summary>
    public TimeSpan NotBeforeTtl { get; set; } = TimeSpan.FromHours(12);

    public TimeSpan SidRevocationTtl => AccessTokenMaxLifetime + RevocationBuffer;
}
