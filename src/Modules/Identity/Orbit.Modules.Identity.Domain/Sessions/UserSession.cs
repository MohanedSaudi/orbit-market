using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Domain.Sessions.Events;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Domain.Sessions;

internal sealed class UserSession : AggregateRoot<UserSessionId>
{
    private const string ReuseRevocationReason = "RefreshTokenReuseDetected";
    private readonly List<string> _rotatedRefreshTokenHashes = [];

    private UserSession()
    {
        UserId = null!;
        KeycloakSessionId = string.Empty;
        CurrentRefreshTokenHash = string.Empty;
    }

    private UserSession(
        UserSessionId id,
        UserId userId,
        string keycloakSessionId,
        string currentRefreshTokenHash,
        DateTimeOffset startedAt,
        DateTimeOffset expiresAt,
        string? deviceInfo,
        string? ipAddress)
        : base(id)
    {
        UserId = userId;
        KeycloakSessionId = keycloakSessionId;
        CurrentRefreshTokenHash = currentRefreshTokenHash;
        Status = SessionStatus.Active;
        StartedAt = startedAt;
        ExpiresAt = expiresAt;
        DeviceInfo = deviceInfo;
        IpAddress = ipAddress;
    }

    public UserId UserId { get; private set; }

    public string KeycloakSessionId { get; private set; }

    public string CurrentRefreshTokenHash { get; private set; }

    public IReadOnlyCollection<string> RotatedRefreshTokenHashes => _rotatedRefreshTokenHashes.AsReadOnly();

    public SessionStatus Status { get; private set; }

    public int RotationCount { get; private set; }

    public string? DeviceInfo { get; private set; }

    public string? IpAddress { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset? LastRotatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public string? RevocationReason { get; private set; }

    public static Result<UserSession> Start(
        UserId userId,
        string keycloakSessionId,
        string refreshTokenHash,
        DateTimeOffset expiresAt,
        string? deviceInfo,
        string? ipAddress,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(userId);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (string.IsNullOrWhiteSpace(keycloakSessionId))
        {
            return SessionErrors.KeycloakSessionIdRequired;
        }

        if (string.IsNullOrWhiteSpace(refreshTokenHash))
        {
            return SessionErrors.RefreshTokenHashRequired;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset utcExpiresAt = expiresAt.ToUniversalTime();
        if (utcExpiresAt <= now)
        {
            return SessionErrors.InvalidExpiration;
        }

        string trimmedSid = keycloakSessionId.Trim();
        string trimmedHash = refreshTokenHash.Trim();
        string? trimmedDevice = string.IsNullOrWhiteSpace(deviceInfo) ? null : deviceInfo.Trim();
        string? trimmedIp = string.IsNullOrWhiteSpace(ipAddress) ? null : ipAddress.Trim();

        UserSessionId id = UserSessionId.New(timeProvider);
        UserSession session = new(id, userId, trimmedSid, trimmedHash, now, utcExpiresAt, trimmedDevice, trimmedIp);
        session.RaiseDomainEvent(new SessionStartedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            id,
            userId,
            trimmedSid));

        return Result.Success(session);
    }

    public Result Rotate(
        string presentedRefreshTokenHash,
        string newRefreshTokenHash,
        DateTimeOffset newExpiresAt,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == SessionStatus.Revoked)
        {
            return SessionErrors.AlreadyRevoked;
        }

        if (string.IsNullOrWhiteSpace(presentedRefreshTokenHash) || string.IsNullOrWhiteSpace(newRefreshTokenHash))
        {
            return SessionErrors.RefreshTokenHashRequired;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string trimmedPresented = presentedRefreshTokenHash.Trim();
        string trimmedNew = newRefreshTokenHash.Trim();

        if (_rotatedRefreshTokenHashes.Contains(trimmedPresented, StringComparer.Ordinal))
        {
            RevokeInternal(ReuseRevocationReason, now, timeProvider);
            RaiseDomainEvent(new RefreshTokenReuseDetectedDomainEvent(
                StronglyTypedId.NewGuid(timeProvider),
                now,
                Id,
                UserId,
                KeycloakSessionId));
            return SessionErrors.RefreshTokenReuseDetected;
        }

        if (!string.Equals(CurrentRefreshTokenHash, trimmedPresented, StringComparison.Ordinal))
        {
            return SessionErrors.InvalidRefreshToken;
        }

        if (now >= ExpiresAt)
        {
            return SessionErrors.Expired;
        }

        DateTimeOffset utcNewExpiresAt = newExpiresAt.ToUniversalTime();
        if (utcNewExpiresAt <= now)
        {
            return SessionErrors.InvalidExpiration;
        }

        _rotatedRefreshTokenHashes.Add(CurrentRefreshTokenHash);
        CurrentRefreshTokenHash = trimmedNew;
        RotationCount++;
        LastRotatedAt = now;
        ExpiresAt = utcNewExpiresAt;

        return Result.Success();
    }

    public Result Revoke(string reason, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == SessionStatus.Revoked)
        {
            return SessionErrors.AlreadyRevoked;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return SessionErrors.RevocationReasonRequired;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        RevokeInternal(reason.Trim(), now, timeProvider);
        return Result.Success();
    }

    public Result Reactivate(DateTimeOffset newExpiresAt, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == SessionStatus.Revoked)
        {
            return SessionErrors.AlreadyRevoked;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset utcNewExpiresAt = newExpiresAt.ToUniversalTime();
        if (utcNewExpiresAt <= now)
        {
            return SessionErrors.InvalidExpiration;
        }

        ExpiresAt = utcNewExpiresAt;
        return Result.Success();
    }

    public void ScrubPii()
    {
        DeviceInfo = null;
        IpAddress = null;
    }

    private void RevokeInternal(string reason, DateTimeOffset now, TimeProvider timeProvider)
    {
        Status = SessionStatus.Revoked;
        RevokedAt = now;
        RevocationReason = reason;

        RaiseDomainEvent(new SessionRevokedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            Id,
            UserId,
            KeycloakSessionId,
            reason));
    }
}
