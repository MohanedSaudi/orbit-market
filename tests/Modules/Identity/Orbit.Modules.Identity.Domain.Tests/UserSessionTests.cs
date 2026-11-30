using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Domain.Sessions;
using Orbit.Modules.Identity.Domain.Sessions.Events;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Domain.Tests;

public sealed class UserSessionTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Start_CreatesActiveSession_AndRaisesSessionStartedEvent()
    {
        FakeTimeProvider clock = new(BaseTime);
        UserId userId = UserId.New(clock);
        DateTimeOffset expiresAt = BaseTime.AddHours(1);

        Result<UserSession> result = UserSession.Start(
            userId,
            "kc-sid-1",
            "hash-v1",
            expiresAt,
            "Chrome / Windows",
            "10.0.0.1",
            clock);

        Assert.True(result.IsSuccess);
        UserSession session = result.Value;
        Assert.Equal(userId, session.UserId);
        Assert.Equal("kc-sid-1", session.KeycloakSessionId);
        Assert.Equal("hash-v1", session.CurrentRefreshTokenHash);
        Assert.Equal(SessionStatus.Active, session.Status);
        Assert.Equal(0, session.RotationCount);
        Assert.Equal(BaseTime, session.StartedAt);
        Assert.Equal(expiresAt, session.ExpiresAt);

        SessionStartedDomainEvent domainEvent = Assert.Single(session.DomainEvents.OfType<SessionStartedDomainEvent>());
        Assert.Equal(session.Id, domainEvent.SessionId);
        Assert.Equal(userId, domainEvent.UserId);
        Assert.Equal("kc-sid-1", domainEvent.KeycloakSessionId);
    }

    [Fact]
    public void Start_ReturnsValidationError_ForInvalidArguments()
    {
        FakeTimeProvider clock = new(BaseTime);
        UserId userId = UserId.New(clock);

        Assert.Equal(ErrorType.Validation, UserSession.Start(userId, " ", "hash-v1", BaseTime.AddHours(1), null, null, clock).Error.Type);
        Assert.Equal(ErrorType.Validation, UserSession.Start(userId, "sid-1", "", BaseTime.AddHours(1), null, null, clock).Error.Type);
        Assert.Equal(ErrorType.Validation, UserSession.Start(userId, "sid-1", "hash-v1", BaseTime, null, null, clock).Error.Type);
    }

    [Fact]
    public void Rotate_WithCurrentToken_UpdatesHashAndIncrementsRotationCount()
    {
        FakeTimeProvider clock = new(BaseTime);
        UserSession session = StartActiveSession(clock);
        session.ClearDomainEvents();

        clock.Advance(TimeSpan.FromMinutes(10));
        DateTimeOffset newExpiry = clock.GetUtcNow().AddHours(1);

        Result result = session.Rotate("hash-v1", "hash-v2", newExpiry, clock);

        Assert.True(result.IsSuccess);
        Assert.Equal(SessionStatus.Active, session.Status);
        Assert.Equal("hash-v2", session.CurrentRefreshTokenHash);
        Assert.Equal(1, session.RotationCount);
        Assert.Equal(clock.GetUtcNow(), session.LastRotatedAt);
        Assert.Equal(newExpiry, session.ExpiresAt);
        Assert.Contains("hash-v1", session.RotatedRefreshTokenHashes);
        Assert.Empty(session.DomainEvents);
    }

    [Fact]
    public void Rotate_WithPreviouslyRotatedToken_RevokesSessionAndRaisesReuseIncidentEvents()
    {
        FakeTimeProvider clock = new(BaseTime);
        UserSession session = StartActiveSession(clock);
        Assert.True(session.Rotate("hash-v1", "hash-v2", BaseTime.AddHours(2), clock).IsSuccess);
        session.ClearDomainEvents();

        clock.Advance(TimeSpan.FromMinutes(5));
        Result reuseResult = session.Rotate("hash-v1", "hash-v3", BaseTime.AddHours(3), clock);

        Assert.True(reuseResult.IsFailure);
        Assert.Equal(SessionErrors.RefreshTokenReuseDetected, reuseResult.Error);
        Assert.Equal(SessionStatus.Revoked, session.Status);
        Assert.Equal(clock.GetUtcNow(), session.RevokedAt);

        RefreshTokenReuseDetectedDomainEvent reuseEvent = Assert.Single(session.DomainEvents.OfType<RefreshTokenReuseDetectedDomainEvent>());
        Assert.Equal(session.Id, reuseEvent.SessionId);
        Assert.Equal(session.UserId, reuseEvent.UserId);
        Assert.Equal("kc-sid-1", reuseEvent.KeycloakSessionId);

        SessionRevokedDomainEvent revokedEvent = Assert.Single(session.DomainEvents.OfType<SessionRevokedDomainEvent>());
        Assert.Equal(session.Id, revokedEvent.SessionId);
        Assert.Equal("kc-sid-1", revokedEvent.KeycloakSessionId);
    }

    [Fact]
    public void Rotate_WithUnknownTokenOrExpiredSession_FailsWithoutReactivating()
    {
        FakeTimeProvider clock = new(BaseTime);
        UserSession session = StartActiveSession(clock);

        Result unknown = session.Rotate("never-seen", "hash-v2", BaseTime.AddHours(2), clock);
        Assert.True(unknown.IsFailure);
        Assert.Equal(SessionErrors.InvalidRefreshToken, unknown.Error);
        Assert.Equal(SessionStatus.Active, session.Status);

        clock.Advance(TimeSpan.FromHours(2));
        Result expired = session.Rotate("hash-v1", "hash-v2", clock.GetUtcNow().AddHours(1), clock);
        Assert.True(expired.IsFailure);
        Assert.Equal(SessionErrors.Expired, expired.Error);
    }

    [Fact]
    public void RevokedSession_NeverBecomesActiveAgain_OnRotateOrReactivate()
    {
        FakeTimeProvider clock = new(BaseTime);
        UserSession session = StartActiveSession(clock);
        session.ClearDomainEvents();

        clock.Advance(TimeSpan.FromMinutes(1));
        Result revoked = session.Revoke("UserLogout", clock);

        Assert.True(revoked.IsSuccess);
        Assert.Equal(SessionStatus.Revoked, session.Status);
        Assert.Equal("UserLogout", session.RevocationReason);
        Assert.Single(session.DomainEvents.OfType<SessionRevokedDomainEvent>());

        Result rotateAfterRevoke = session.Rotate("hash-v1", "hash-v2", BaseTime.AddHours(2), clock);
        Assert.True(rotateAfterRevoke.IsFailure);
        Assert.Equal(SessionErrors.AlreadyRevoked, rotateAfterRevoke.Error);
        Assert.Equal(SessionStatus.Revoked, session.Status);

        Result reactivateAfterRevoke = session.Reactivate(clock.GetUtcNow().AddHours(2), clock);
        Assert.True(reactivateAfterRevoke.IsFailure);
        Assert.Equal(SessionErrors.AlreadyRevoked, reactivateAfterRevoke.Error);
        Assert.Equal(SessionStatus.Revoked, session.Status);

        Result revokeAgain = session.Revoke("Duplicate", clock);
        Assert.True(revokeAgain.IsFailure);
        Assert.Equal(SessionErrors.AlreadyRevoked, revokeAgain.Error);
    }

    [Fact]
    public void Revoke_WithEmptyReason_ReturnsValidationError()
    {
        FakeTimeProvider clock = new(BaseTime);
        UserSession session = StartActiveSession(clock);

        Result result = session.Revoke("   ", clock);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Equal(SessionStatus.Active, session.Status);
    }

    [Fact]
    public void RotateAndReactivate_ValidateInputsOnActiveSession()
    {
        FakeTimeProvider clock = new(BaseTime);
        UserSession session = StartActiveSession(clock);

        Assert.Equal(SessionErrors.RefreshTokenHashRequired, session.Rotate("", "hash-v2", BaseTime.AddHours(2), clock).Error);
        Assert.Equal(SessionErrors.InvalidExpiration, session.Rotate("hash-v1", "hash-v2", BaseTime, clock).Error);
        Assert.Equal(SessionErrors.InvalidExpiration, session.Reactivate(BaseTime, clock).Error);

        DateTimeOffset extended = BaseTime.AddHours(3);
        Assert.True(session.Reactivate(extended, clock).IsSuccess);
        Assert.Equal(extended, session.ExpiresAt);
    }

    private static UserSession StartActiveSession(FakeTimeProvider clock) =>
        UserSession.Start(
            UserId.New(clock),
            "kc-sid-1",
            "hash-v1",
            BaseTime.AddHours(1),
            "Device",
            "127.0.0.1",
            clock).Value;
}
