using System.Security.Cryptography;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

using Orbit.Bff.Observability;
using Orbit.Bff.Security;

namespace Orbit.Bff.Sessions;

internal static class BffSessionConstants
{
    public const string SessionKeyItem = "orbit.bff.session_key";
    public const string DataProtectionPurpose = "Orbit.Bff.SessionTicket.v1";
}

internal sealed class RedisTicketStore(
    IBffSessionBackend backend,
    IDataProtectionProvider dataProtectionProvider,
    TimeProvider clock,
    IOptions<BffSessionOptions> options,
    ILogger<RedisTicketStore> logger) : ITicketStore
{
    private readonly IDataProtector _protector = dataProtectionProvider.CreateProtector(BffSessionConstants.DataProtectionPurpose);
    private readonly BffSessionOptions _options = options.Value;

    public Task<string> StoreAsync(AuthenticationTicket ticket) =>
        StoreAsync(ticket, CancellationToken.None);

    public async Task<string> StoreAsync(AuthenticationTicket ticket, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ticket);

        string key = Guid.CreateVersion7().ToString("N");
        await SaveProtectedTicketAsync(key, ticket, cancellationToken);
        return key;
    }

    public Task RenewAsync(string key, AuthenticationTicket ticket) =>
        RenewAsync(key, ticket, CancellationToken.None);

    public async Task RenewAsync(string key, AuthenticationTicket ticket, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(ticket);

        await SaveProtectedTicketAsync(key, ticket, cancellationToken);
    }

    public Task<AuthenticationTicket?> RetrieveAsync(string key) =>
        RetrieveAsync(key, CancellationToken.None);

    public async Task<AuthenticationTicket?> RetrieveAsync(string key, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        byte[]? protectedBytes = await backend.GetTicketAsync(key, cancellationToken);
        if (protectedBytes is null)
        {
            return null;
        }

        AuthenticationTicket? ticket;
        try
        {
            byte[] rawBytes = _protector.Unprotect(protectedBytes);
            ticket = TicketSerializer.Default.Deserialize(rawBytes);
        }
        catch (CryptographicException ex)
        {
            BffLog.TicketUnprotectFailed(logger, ex);
            await backend.RemoveTicketAsync(key, cancellationToken);
            return null;
        }

        if (ticket is null)
        {
            return null;
        }

        string? oidcSid = ticket.Principal.FindFirst("sid")?.Value;
        if (!string.IsNullOrWhiteSpace(oidcSid) &&
            await backend.IsOidcSessionRevokedAsync(oidcSid, cancellationToken))
        {
            await backend.RemoveTicketAsync(key, cancellationToken);
            return null;
        }

        ticket.Properties.Items[BffSessionConstants.SessionKeyItem] = key;
        return ticket;
    }

    public Task RemoveAsync(string key) =>
        RemoveAsync(key, CancellationToken.None);

    public async Task RemoveAsync(string key, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        await backend.RemoveTicketAsync(key, cancellationToken);
    }

    public async Task RevokeSessionAsync(string? sessionKey, string? oidcSessionId, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(sessionKey))
        {
            await backend.RemoveTicketAsync(sessionKey, cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(oidcSessionId))
        {
            await RevokeByOidcSessionIdAsync(oidcSessionId, cancellationToken);
        }
    }

    public async Task<int> RevokeByOidcSessionIdAsync(string oidcSessionId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(oidcSessionId);

        IReadOnlyList<string> removed = await backend.RemoveByOidcSessionIdAsync(oidcSessionId, cancellationToken);
        TimeSpan revocationTtl = TimeSpan.FromHours(_options.MaxLifetimeHours);
        await backend.MarkOidcSessionRevokedAsync(oidcSessionId, revocationTtl, cancellationToken);
        return removed.Count;
    }

    private async Task SaveProtectedTicketAsync(string key, AuthenticationTicket ticket, CancellationToken cancellationToken)
    {
        ticket.Properties.Items[BffSessionConstants.SessionKeyItem] = key;
        byte[] rawBytes = TicketSerializer.Default.Serialize(ticket);
        byte[] protectedBytes = _protector.Protect(rawBytes);

        TimeSpan ttl = ComputeTtl(ticket.Properties.ExpiresUtc);
        string? oidcSid = ticket.Principal.FindFirst("sid")?.Value;
        await backend.SetTicketAsync(key, protectedBytes, ttl, oidcSid, cancellationToken);
    }

    private TimeSpan ComputeTtl(DateTimeOffset? expiresUtc)
    {
        TimeSpan defaultTtl = TimeSpan.FromMinutes(_options.IdleTimeoutMinutes);
        TimeSpan maxTtl = TimeSpan.FromHours(_options.MaxLifetimeHours);

        if (expiresUtc is null)
        {
            return defaultTtl;
        }

        TimeSpan remaining = expiresUtc.Value - clock.GetUtcNow();
        if (remaining <= TimeSpan.Zero)
        {
            return TimeSpan.FromSeconds(1);
        }

        return remaining > maxTtl ? maxTtl : remaining;
    }
}
