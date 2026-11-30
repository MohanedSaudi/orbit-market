using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Domain.UserProfiles.Events;

namespace Orbit.Modules.Identity.Domain.UserProfiles;

internal sealed class UserProfile : AggregateRoot<UserId>
{
    private UserProfile()
    {
        KeycloakSubjectId = string.Empty;
    }

    private UserProfile(
        UserId id,
        string keycloakSubjectId,
        Email email,
        string? displayName,
        PhoneNumber? phoneNumber,
        DateTimeOffset createdAt)
        : base(id)
    {
        KeycloakSubjectId = keycloakSubjectId;
        Email = email;
        DisplayName = displayName;
        PhoneNumber = phoneNumber;
        Status = UserProfileStatus.Active;
        CreatedAt = createdAt;
    }

    public string KeycloakSubjectId { get; private set; }

    public Email? Email { get; private set; }

    public PhoneNumber? PhoneNumber { get; private set; }

    public string? DisplayName { get; private set; }

    public bool EmailVerified { get; private set; }

    public DateTimeOffset? EmailVerifiedAt { get; private set; }

    public UserProfileStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? DeletionRequestedAt { get; private set; }

    public DateTimeOffset? DeletionGraceEndsAt { get; private set; }

    public DateTimeOffset? AnonymizedAt { get; private set; }

    public static Result<UserProfile> Register(
        string keycloakSubjectId,
        Email email,
        string? displayName,
        PhoneNumber? phoneNumber,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(email);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (string.IsNullOrWhiteSpace(keycloakSubjectId))
        {
            return UserProfileErrors.KeycloakSubjectRequired;
        }

        string trimmedSubject = keycloakSubjectId.Trim();
        string? normalizedName = string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim();
        DateTimeOffset now = timeProvider.GetUtcNow();
        UserId id = UserId.New(timeProvider);

        UserProfile profile = new(id, trimmedSubject, email, normalizedName, phoneNumber, now);
        profile.RaiseDomainEvent(new UserRegisteredDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            id,
            trimmedSubject,
            email.Value));

        return Result.Success(profile);
    }

    public Result VerifyEmail(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == UserProfileStatus.Anonymized)
        {
            return UserProfileErrors.AlreadyAnonymized;
        }

        if (EmailVerified)
        {
            return Result.Success();
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        EmailVerified = true;
        EmailVerifiedAt = now;

        RaiseDomainEvent(new EmailVerifiedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            Id,
            Email?.Value ?? string.Empty));

        return Result.Success();
    }

    public Result UpdatePhoneNumber(PhoneNumber? phoneNumber)
    {
        if (Status == UserProfileStatus.Anonymized)
        {
            return UserProfileErrors.AlreadyAnonymized;
        }

        PhoneNumber = phoneNumber;
        return Result.Success();
    }

    public Result RequestDeletion(TimeSpan gracePeriod, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (gracePeriod <= TimeSpan.Zero)
        {
            return UserProfileErrors.InvalidDeletionGracePeriod;
        }

        if (Status == UserProfileStatus.Anonymized)
        {
            return UserProfileErrors.AlreadyAnonymized;
        }

        if (Status == UserProfileStatus.PendingDeletion)
        {
            return UserProfileErrors.DeletionAlreadyRequested;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset graceEndsAt = now.Add(gracePeriod);

        Status = UserProfileStatus.PendingDeletion;
        DeletionRequestedAt = now;
        DeletionGraceEndsAt = graceEndsAt;

        RaiseDomainEvent(new UserDeletionRequestedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            Id,
            graceEndsAt));

        return Result.Success();
    }

    public Result Anonymize(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == UserProfileStatus.Anonymized)
        {
            return UserProfileErrors.AlreadyAnonymized;
        }

        if (Status != UserProfileStatus.PendingDeletion)
        {
            return UserProfileErrors.DeletionNotRequested;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (DeletionGraceEndsAt.HasValue && now < DeletionGraceEndsAt.Value)
        {
            return UserProfileErrors.DeletionGracePeriodNotElapsed;
        }

        Email = null;
        PhoneNumber = null;
        DisplayName = null;
        Status = UserProfileStatus.Anonymized;
        AnonymizedAt = now;

        RaiseDomainEvent(new UserAnonymizedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            Id));

        return Result.Success();
    }
}
