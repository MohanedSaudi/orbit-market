using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Domain.Applications;
using Orbit.Modules.Vendors.Domain.Stores.Events;

namespace Orbit.Modules.Vendors.Domain.Stores;

/// <summary>
/// Store aggregate root enforcing store-scoped resource ownership and the one-active-owner invariant.
/// </summary>
internal sealed class Store : AggregateRoot<StoreId>
{
    public const int MaxNameLength = 200;
    public const int MaxSuspensionReasonLength = 500;

    private readonly List<StoreMember> _members = [];

    private Store()
    {
        ApplicationId = null!;
        Name = string.Empty;
        Settings = StoreSettings.Empty;
    }

    private Store(
        StoreId id,
        VendorApplicationId applicationId,
        string name,
        string? nameAr,
        DateTimeOffset createdAt)
        : base(id)
    {
        ApplicationId = applicationId;
        Name = name;
        NameAr = nameAr;
        Status = StoreStatus.Active;
        Settings = StoreSettings.Empty;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public VendorApplicationId ApplicationId { get; private set; }

    public string Name { get; private set; }

    public string? NameAr { get; private set; }

    public StoreStatus Status { get; private set; }

    public StoreSettings Settings { get; private set; }

    public string? SuspensionReason { get; private set; }

    public DateTimeOffset? SuspendedAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<StoreMember> Members => _members.AsReadOnly();

    public bool IsActive => Status == StoreStatus.Active;

    public static Result<Store> CreateFromApproval(
        VendorApplicationId applicationId,
        Guid ownerUserId,
        string? ownerEmail,
        string? name,
        string? nameAr,
        TimeProvider timeProvider,
        StoreId? storeId = null)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (applicationId is null)
        {
            return StoreErrors.ApplicationRequired;
        }

        if (ownerUserId == Guid.Empty)
        {
            return StoreErrors.OwnerUserRequired;
        }

        string? normalizedEmail = NormalizeEmail(ownerEmail);
        if (normalizedEmail is null)
        {
            return StoreErrors.MemberEmailRequired;
        }

        Result<(string Name, string? NameAr)> nameResult = ValidateName(name, nameAr);
        if (nameResult.IsFailure)
        {
            return Result.Failure<Store>(nameResult.Error);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Store store = new(
            storeId ?? StoreId.New(timeProvider),
            applicationId,
            nameResult.Value.Name,
            nameResult.Value.NameAr,
            now);

        store._members.Add(StoreMember.CreateOwner(store.Id, ownerUserId, normalizedEmail, timeProvider));
        return Result.Success(store);
    }

    public bool IsActiveOwner(Guid userId) =>
        userId != Guid.Empty &&
        _members.Any(m => m.UserId == userId && m.Role == StoreMemberRole.Owner && m.Status == StoreMemberStatus.Active);

    public bool IsActiveMember(Guid userId) =>
        userId != Guid.Empty &&
        _members.Any(m => m.UserId == userId && m.Status == StoreMemberStatus.Active);

    public Result UpdateProfile(
        Guid actorUserId,
        string? name,
        string? nameAr,
        StoreSettings settings,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (!IsActiveOwner(actorUserId))
        {
            return StoreErrors.UnauthorizedStoreAction;
        }

        if (!IsActive)
        {
            return StoreErrors.StoreSuspended;
        }

        if (settings is null)
        {
            return StoreErrors.SettingsRequired;
        }

        Result<(string Name, string? NameAr)> nameResult = ValidateName(name, nameAr);
        if (nameResult.IsFailure)
        {
            return nameResult;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Name = nameResult.Value.Name;
        NameAr = nameResult.Value.NameAr;
        Settings = settings;
        UpdatedAt = now;

        RaiseDomainEvent(new VendorProfileChangedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            Id,
            Name,
            NameAr));

        return Result.Success();
    }

    public Result Suspend(string? reason, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == StoreStatus.Suspended)
        {
            return StoreErrors.AlreadySuspended;
        }

        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > MaxSuspensionReasonLength)
        {
            return StoreErrors.SuspensionReasonRequired;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string trimmedReason = reason.Trim();
        Status = StoreStatus.Suspended;
        SuspensionReason = trimmedReason;
        SuspendedAt = now;
        UpdatedAt = now;

        RaiseDomainEvent(new VendorSuspendedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            Id,
            trimmedReason));

        return Result.Success();
    }

    public Result Reinstate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status != StoreStatus.Suspended)
        {
            return StoreErrors.NotSuspended;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = StoreStatus.Active;
        SuspensionReason = null;
        SuspendedAt = null;
        UpdatedAt = now;

        RaiseDomainEvent(new VendorReinstatedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            Id));

        return Result.Success();
    }

    public Result<StoreMember> InviteStaff(
        Guid actorUserId,
        string? email,
        Guid? invitedUserId,
        StoreMemberRole role,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (!IsActiveOwner(actorUserId))
        {
            return StoreErrors.UnauthorizedStoreAction;
        }

        if (!IsActive)
        {
            return StoreErrors.StoreSuspended;
        }

        string? normalizedEmail = NormalizeEmail(email);
        if (normalizedEmail is null)
        {
            return StoreErrors.MemberEmailRequired;
        }

        Guid? sanitizedUserId = invitedUserId == Guid.Empty ? null : invitedUserId;
        bool duplicate = _members.Any(m =>
            string.Equals(m.Email, normalizedEmail, StringComparison.Ordinal) ||
            (sanitizedUserId.HasValue && m.UserId == sanitizedUserId.Value));
        if (duplicate)
        {
            return StoreErrors.MemberAlreadyExists;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        StoreMember member = StoreMember.CreateInvitation(Id, normalizedEmail, sanitizedUserId, role, timeProvider);
        _members.Add(member);
        UpdatedAt = now;

        RaiseDomainEvent(new StaffInvitedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            Id,
            sanitizedUserId,
            normalizedEmail,
            ToIdentityRoleName(role)));

        return Result.Success(member);
    }

    public Result AcceptInvitation(
        StoreMemberId memberId,
        Guid userId,
        string? userEmail,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(memberId);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (!IsActive)
        {
            return StoreErrors.StoreSuspended;
        }

        if (userId == Guid.Empty)
        {
            return StoreErrors.OwnerUserRequired;
        }

        StoreMember? member = _members.FirstOrDefault(m => m.Id == memberId);
        if (member is null)
        {
            return StoreErrors.MemberNotFound;
        }

        if (member.Status != StoreMemberStatus.Invited)
        {
            return StoreErrors.InvitationNotPending;
        }

        if (member.UserId.HasValue && member.UserId.Value != userId)
        {
            return StoreErrors.InvitedUserMismatch;
        }

        string? normalizedEmail = NormalizeEmail(userEmail);
        if (normalizedEmail is not null && !string.Equals(member.Email, normalizedEmail, StringComparison.Ordinal))
        {
            return StoreErrors.InvitedUserMismatch;
        }

        member.Accept(userId, normalizedEmail, timeProvider);
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    public Result RemoveMember(Guid actorUserId, StoreMemberId memberId, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(memberId);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (!IsActiveOwner(actorUserId))
        {
            return StoreErrors.UnauthorizedStoreAction;
        }

        StoreMember? member = _members.FirstOrDefault(m => m.Id == memberId);
        if (member is null)
        {
            return StoreErrors.MemberNotFound;
        }

        if (IsSoleActiveOwner(member))
        {
            return StoreErrors.OwnerRequired;
        }

        _members.Remove(member);
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    public Result ChangeMemberRole(
        Guid actorUserId,
        StoreMemberId memberId,
        StoreMemberRole newRole,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(memberId);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (!IsActiveOwner(actorUserId))
        {
            return StoreErrors.UnauthorizedStoreAction;
        }

        StoreMember? member = _members.FirstOrDefault(m => m.Id == memberId);
        if (member is null)
        {
            return StoreErrors.MemberNotFound;
        }

        if (member.Role == newRole)
        {
            return Result.Success();
        }

        if (newRole != StoreMemberRole.Owner && IsSoleActiveOwner(member))
        {
            return StoreErrors.OwnerRequired;
        }

        member.ChangeRole(newRole);
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    private bool IsSoleActiveOwner(StoreMember candidate)
    {
        if (candidate.Role != StoreMemberRole.Owner || candidate.Status != StoreMemberStatus.Active)
        {
            return false;
        }

        return _members.Count(m => m.Role == StoreMemberRole.Owner && m.Status == StoreMemberStatus.Active) <= 1;
    }

    private static string ToIdentityRoleName(StoreMemberRole role) => role switch
    {
        StoreMemberRole.Owner => "VendorOwner",
        _ => "VendorStaff"
    };

    private static string? NormalizeEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        string normalized = email.Trim().ToLowerInvariant();
        return normalized.Length <= StoreMember.MaxEmailLength ? normalized : null;
    }

    private static Result<(string Name, string? NameAr)> ValidateName(string? name, string? nameAr)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return StoreErrors.NameRequired;
        }

        string trimmedName = name.Trim();
        if (trimmedName.Length > MaxNameLength)
        {
            return StoreErrors.NameTooLong;
        }

        string? trimmedAr = string.IsNullOrWhiteSpace(nameAr) ? null : nameAr.Trim();
        if (trimmedAr is not null && trimmedAr.Length > MaxNameLength)
        {
            return StoreErrors.NameTooLong;
        }

        return Result.Success((trimmedName, trimmedAr));
    }
}
