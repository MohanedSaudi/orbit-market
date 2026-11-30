using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Domain.Security.Events;
using Orbit.Modules.Identity.Domain.Sessions;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Domain.Security;

internal sealed class SecurityIncident : AggregateRoot<SecurityIncidentId>
{
    private SecurityIncident()
    {
        UserId = null!;
        Event = null!;
    }

    private SecurityIncident(
        SecurityIncidentId id,
        UserId userId,
        UserSessionId? sessionId,
        IncidentSeverity severity,
        SecurityEvent securityEvent,
        DateTimeOffset occurredAt)
        : base(id)
    {
        UserId = userId;
        SessionId = sessionId;
        Severity = severity;
        Event = securityEvent;
        OccurredAt = occurredAt;
    }

    public UserId UserId { get; private set; }

    public UserSessionId? SessionId { get; private set; }

    public IncidentSeverity Severity { get; private set; }

    public SecurityEvent Event { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public bool IsResolved => ResolvedAt.HasValue;

    public DateTimeOffset? ResolvedAt { get; private set; }

    public string? ResolutionNote { get; private set; }

    public static Result<SecurityIncident> Raise(
        UserId userId,
        IncidentSeverity severity,
        SecurityEvent securityEvent,
        TimeProvider timeProvider,
        UserSessionId? sessionId = null)
    {
        ArgumentNullException.ThrowIfNull(userId);
        ArgumentNullException.ThrowIfNull(securityEvent);
        ArgumentNullException.ThrowIfNull(timeProvider);

        DateTimeOffset now = timeProvider.GetUtcNow();
        SecurityIncidentId id = SecurityIncidentId.New(timeProvider);
        SecurityIncident incident = new(id, userId, sessionId, severity, securityEvent, now);

        incident.RaiseDomainEvent(new SecurityIncidentRaisedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            id,
            userId,
            sessionId,
            severity,
            securityEvent.EventType,
            securityEvent.Summary));

        return Result.Success(incident);
    }

    public static Result<SecurityIncident> RecordAccountLocked(
        UserId userId,
        string reason,
        string? ipAddress,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(userId);
        ArgumentNullException.ThrowIfNull(timeProvider);

        DateTimeOffset now = timeProvider.GetUtcNow();
        Result<SecurityEvent> eventResult = SecurityEvent.Create(
            SecurityEventTypes.AccountLocked,
            reason,
            ipAddress,
            null,
            now);

        if (eventResult.IsFailure)
        {
            return eventResult.Error;
        }

        Result<SecurityIncident> incidentResult = Raise(
            userId,
            IncidentSeverity.High,
            eventResult.Value,
            timeProvider);

        if (incidentResult.IsFailure)
        {
            return incidentResult.Error;
        }

        incidentResult.Value.RaiseDomainEvent(new AccountLockedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            userId,
            eventResult.Value.Summary,
            eventResult.Value.IpAddress));

        return incidentResult;
    }

    public Result Resolve(string resolutionNote, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (IsResolved)
        {
            return SecurityIncidentErrors.AlreadyResolved;
        }

        if (string.IsNullOrWhiteSpace(resolutionNote))
        {
            return SecurityIncidentErrors.ResolutionNoteRequired;
        }

        ResolvedAt = timeProvider.GetUtcNow();
        ResolutionNote = resolutionNote.Trim();
        return Result.Success();
    }
}
