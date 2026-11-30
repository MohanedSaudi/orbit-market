using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Domain.Security;
using Orbit.Modules.Identity.Domain.Security.Events;
using Orbit.Modules.Identity.Domain.Sessions;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Domain.Tests;

public sealed class SecurityIncidentTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SecurityEvent_Create_ValidatesAndNormalizesFields()
    {
        Result<SecurityEvent> valid = SecurityEvent.Create(
            SecurityEventTypes.AbnormalLogin,
            "  Login from unfamiliar ASN  ",
            " 198.51.100.10 ",
            " curl/8.0 ",
            BaseTime);

        Assert.True(valid.IsSuccess);
        Assert.Equal(SecurityEventTypes.AbnormalLogin, valid.Value.EventType);
        Assert.Equal("Login from unfamiliar ASN", valid.Value.Summary);
        Assert.Equal("198.51.100.10", valid.Value.IpAddress);
        Assert.Equal("curl/8.0", valid.Value.UserAgent);

        Assert.Equal(ErrorType.Validation, SecurityEvent.Create("", "summary", null, null, BaseTime).Error.Type);
        Assert.Equal(ErrorType.Validation, SecurityEvent.Create(SecurityEventTypes.AbnormalLogin, "  ", null, null, BaseTime).Error.Type);
    }

    [Fact]
    public void Raise_CreatesOpenIncident_AndRaisesSecurityIncidentRaisedEvent()
    {
        FakeTimeProvider clock = new(BaseTime);
        UserId userId = UserId.New(clock);
        UserSessionId sessionId = UserSessionId.New(clock);
        SecurityEvent securityEvent = SecurityEvent.Create(
            SecurityEventTypes.RefreshTokenReuse,
            "Rotated refresh token presented again",
            "203.0.113.5",
            null,
            BaseTime).Value;

        Result<SecurityIncident> result = SecurityIncident.Raise(
            userId,
            IncidentSeverity.Critical,
            securityEvent,
            clock,
            sessionId);

        Assert.True(result.IsSuccess);
        SecurityIncident incident = result.Value;
        Assert.Equal(userId, incident.UserId);
        Assert.Equal(sessionId, incident.SessionId);
        Assert.Equal(IncidentSeverity.Critical, incident.Severity);
        Assert.Equal(securityEvent, incident.Event);
        Assert.False(incident.IsResolved);
        Assert.Null(incident.ResolvedAt);

        SecurityIncidentRaisedDomainEvent raised = Assert.Single(incident.DomainEvents.OfType<SecurityIncidentRaisedDomainEvent>());
        Assert.Equal(incident.Id, raised.IncidentId);
        Assert.Equal(userId, raised.UserId);
        Assert.Equal(IncidentSeverity.Critical, raised.Severity);
    }

    [Fact]
    public void RecordAccountLocked_RaisesBothIncidentAndAccountLockedEvents()
    {
        FakeTimeProvider clock = new(BaseTime);
        UserId userId = UserId.New(clock);

        Result<SecurityIncident> result = SecurityIncident.RecordAccountLocked(
            userId,
            "Brute-force login threshold exceeded",
            "203.0.113.9",
            clock);

        Assert.True(result.IsSuccess);
        SecurityIncident incident = result.Value;
        Assert.Equal(IncidentSeverity.High, incident.Severity);
        Assert.Equal(SecurityEventTypes.AccountLocked, incident.Event.EventType);
        Assert.Single(incident.DomainEvents.OfType<SecurityIncidentRaisedDomainEvent>());
        AccountLockedDomainEvent lockedEvent = Assert.Single(incident.DomainEvents.OfType<AccountLockedDomainEvent>());
        Assert.Equal(userId, lockedEvent.UserId);
    }

    [Fact]
    public void Resolve_MarksIncidentResolved_AndRejectsEmptyOrDuplicateResolution()
    {
        FakeTimeProvider clock = new(BaseTime);
        SecurityEvent securityEvent = SecurityEvent.Create(
            SecurityEventTypes.AbnormalLogin,
            "Suspicious geo jump",
            null,
            null,
            BaseTime).Value;
        SecurityIncident incident = SecurityIncident.Raise(UserId.New(clock), IncidentSeverity.Medium, securityEvent, clock).Value;

        Result emptyNote = incident.Resolve("  ", clock);
        Assert.True(emptyNote.IsFailure);
        Assert.Equal(ErrorType.Validation, emptyNote.Error.Type);

        clock.Advance(TimeSpan.FromMinutes(15));
        Result resolved = incident.Resolve("Confirmed legitimate travel with buyer", clock);
        Assert.True(resolved.IsSuccess);
        Assert.True(incident.IsResolved);
        Assert.Equal(BaseTime.AddMinutes(15), incident.ResolvedAt);
        Assert.Equal("Confirmed legitimate travel with buyer", incident.ResolutionNote);

        Result duplicate = incident.Resolve("Second resolve", clock);
        Assert.True(duplicate.IsFailure);
        Assert.Equal(SecurityIncidentErrors.AlreadyResolved, duplicate.Error);
    }

    [Fact]
    public void RecordAccountLocked_WithEmptyReason_ReturnsValidationError()
    {
        FakeTimeProvider clock = new(BaseTime);

        Result<SecurityIncident> result = SecurityIncident.RecordAccountLocked(UserId.New(clock), " ", null, clock);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
    }

    [Fact]
    public void RecordPasswordChanged_CreatesAuditRecord_AndRaisesOnlyPasswordChangedDomainEvent()
    {
        FakeTimeProvider clock = new(BaseTime);
        UserId userId = UserId.New(clock);

        Result<SecurityIncident> result = SecurityIncident.RecordPasswordChanged(userId, "198.51.100.5", clock);

        Assert.True(result.IsSuccess);
        SecurityIncident record = result.Value;
        Assert.Equal(IncidentSeverity.Low, record.Severity);
        Assert.Equal(SecurityEventTypes.PasswordChanged, record.Event.EventType);
        Assert.Equal("198.51.100.5", record.Event.IpAddress);
        Assert.Empty(record.DomainEvents.OfType<SecurityIncidentRaisedDomainEvent>());
        PasswordChangedDomainEvent ev = Assert.Single(record.DomainEvents.OfType<PasswordChangedDomainEvent>());
        Assert.Equal(userId, ev.UserId);
        Assert.Equal("198.51.100.5", ev.IpAddress);
    }

    [Fact]
    public void RecordMfaEnrolled_CreatesAuditRecord_AndRaisesOnlyMfaEnrolledDomainEvent()
    {
        FakeTimeProvider clock = new(BaseTime);
        UserId userId = UserId.New(clock);

        Result<SecurityIncident> result = SecurityIncident.RecordMfaEnrolled(userId, " TOTP ", "198.51.100.8", "Firefox", clock);

        Assert.True(result.IsSuccess);
        SecurityIncident record = result.Value;
        Assert.Equal(IncidentSeverity.Low, record.Severity);
        Assert.Equal(SecurityEventTypes.MfaEnrolled, record.Event.EventType);
        Assert.Empty(record.DomainEvents.OfType<SecurityIncidentRaisedDomainEvent>());
        MfaEnrolledDomainEvent ev = Assert.Single(record.DomainEvents.OfType<MfaEnrolledDomainEvent>());
        Assert.Equal(userId, ev.UserId);
        Assert.Equal("TOTP", ev.FactorType);

        Result<SecurityIncident> invalid = SecurityIncident.RecordMfaEnrolled(userId, " ", null, null, clock);
        Assert.True(invalid.IsFailure);
        Assert.Equal(ErrorType.Validation, invalid.Error.Type);
    }
}
