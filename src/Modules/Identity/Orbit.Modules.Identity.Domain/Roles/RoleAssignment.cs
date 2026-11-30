using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Domain.Roles.Events;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Domain.Roles;

internal sealed class RoleAssignment : AggregateRoot<RoleAssignmentId>
{
    private readonly List<RoleName> _roles = [];

    private RoleAssignment()
    {
        UserId = null!;
    }

    private RoleAssignment(RoleAssignmentId id, UserId userId, DateTimeOffset createdAt)
        : base(id)
    {
        UserId = userId;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public UserId UserId { get; private set; }

    public IReadOnlyCollection<RoleName> Roles => _roles.AsReadOnly();

    public bool IsSuspended { get; private set; }

    public DateTimeOffset? SuspendedAt { get; private set; }

    public string? SuspensionReason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static RoleAssignment Create(UserId userId, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(userId);
        ArgumentNullException.ThrowIfNull(timeProvider);

        DateTimeOffset now = timeProvider.GetUtcNow();
        return new RoleAssignment(RoleAssignmentId.New(timeProvider), userId, now);
    }

    public Result Grant(RoleName role, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(role);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (IsSuspended)
        {
            return RoleAssignmentErrors.UserSuspended;
        }

        if (_roles.Contains(role))
        {
            return RoleAssignmentErrors.DuplicateRole;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        _roles.Add(role);
        UpdatedAt = now;

        RaiseDomainEvent(new RoleGrantedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            UserId,
            role.Value));

        return Result.Success();
    }

    public Result Revoke(RoleName role, string reason, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(role);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (string.IsNullOrWhiteSpace(reason))
        {
            return RoleAssignmentErrors.RevocationReasonRequired;
        }

        if (!_roles.Remove(role))
        {
            return RoleAssignmentErrors.RoleNotAssigned;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string trimmedReason = reason.Trim();
        UpdatedAt = now;

        RaiseDomainEvent(new RoleRevokedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            UserId,
            role.Value,
            trimmedReason));

        return Result.Success();
    }

    public Result Suspend(string reason, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (IsSuspended)
        {
            return RoleAssignmentErrors.AlreadySuspended;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return RoleAssignmentErrors.SuspensionReasonRequired;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string trimmedReason = reason.Trim();
        IsSuspended = true;
        SuspendedAt = now;
        SuspensionReason = trimmedReason;
        UpdatedAt = now;

        RaiseDomainEvent(new UserSuspendedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            UserId,
            trimmedReason));

        return Result.Success();
    }

    public Result Reinstate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (!IsSuspended)
        {
            return RoleAssignmentErrors.NotSuspended;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        IsSuspended = false;
        SuspendedAt = null;
        SuspensionReason = null;
        UpdatedAt = now;

        return Result.Success();
    }
}
