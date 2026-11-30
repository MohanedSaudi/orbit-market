using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Domain.UserProfiles;
using Orbit.Modules.Identity.Domain.UserProfiles.Events;

namespace Orbit.Modules.Identity.Domain.Tests;

public sealed class UserProfileTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Register_CreatesActiveUnverifiedProfile_AndRaisesUserRegisteredEvent()
    {
        FakeTimeProvider clock = new(BaseTime);
        Email email = Email.Create("Buyer@Orbit.EG").Value;
        PhoneNumber phone = PhoneNumber.Create("01012345678").Value;

        Result<UserProfile> result = UserProfile.Register("kc-sub-1", email, "  Mona Ali  ", phone, clock);

        Assert.True(result.IsSuccess);
        UserProfile profile = result.Value;
        Assert.Equal("kc-sub-1", profile.KeycloakSubjectId);
        Assert.Equal(email, profile.Email);
        Assert.Equal(phone, profile.PhoneNumber);
        Assert.Equal("Mona Ali", profile.DisplayName);
        Assert.False(profile.EmailVerified);
        Assert.Null(profile.EmailVerifiedAt);
        Assert.Equal(UserProfileStatus.Active, profile.Status);
        Assert.Equal(BaseTime, profile.CreatedAt);

        UserRegisteredDomainEvent domainEvent = Assert.Single(profile.DomainEvents.OfType<UserRegisteredDomainEvent>());
        Assert.Equal(profile.Id, domainEvent.UserId);
        Assert.Equal(email.Value, domainEvent.Email);
        Assert.Equal("kc-sub-1", domainEvent.KeycloakSubjectId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Register_ReturnsValidationError_WhenKeycloakSubjectMissing(string? subjectId)
    {
        FakeTimeProvider clock = new(BaseTime);
        Email email = Email.Create("buyer@orbit.eg").Value;

        Result<UserProfile> result = UserProfile.Register(subjectId!, email, "Buyer", null, clock);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Equal(UserProfileErrors.KeycloakSubjectRequired, result.Error);
    }

    [Fact]
    public void VerifyEmail_MarksVerifiedOnce_AndIsIdempotentOnSubsequentCalls()
    {
        FakeTimeProvider clock = new(BaseTime);
        UserProfile profile = UserProfile.Register("kc-sub-2", Email.Create("user@orbit.eg").Value, null, null, clock).Value;
        profile.ClearDomainEvents();

        clock.Advance(TimeSpan.FromMinutes(5));
        Result first = profile.VerifyEmail(clock);

        Assert.True(first.IsSuccess);
        Assert.True(profile.EmailVerified);
        Assert.Equal(BaseTime.AddMinutes(5), profile.EmailVerifiedAt);
        Assert.Single(profile.DomainEvents.OfType<EmailVerifiedDomainEvent>());

        clock.Advance(TimeSpan.FromMinutes(10));
        Result second = profile.VerifyEmail(clock);

        Assert.True(second.IsSuccess);
        Assert.Equal(BaseTime.AddMinutes(5), profile.EmailVerifiedAt);
        Assert.Single(profile.DomainEvents.OfType<EmailVerifiedDomainEvent>());
    }

    [Fact]
    public void RequestDeletion_EntersPendingDeletionWithGraceWindow_AndRejectsDuplicateOrInvalidGrace()
    {
        FakeTimeProvider clock = new(BaseTime);
        UserProfile profile = UserProfile.Register("kc-sub-3", Email.Create("del@orbit.eg").Value, "Test", null, clock).Value;
        profile.ClearDomainEvents();

        Result badGrace = profile.RequestDeletion(TimeSpan.Zero, clock);
        Assert.True(badGrace.IsFailure);
        Assert.Equal(ErrorType.Validation, badGrace.Error.Type);

        TimeSpan gracePeriod = TimeSpan.FromDays(30);
        Result requested = profile.RequestDeletion(gracePeriod, clock);

        Assert.True(requested.IsSuccess);
        Assert.Equal(UserProfileStatus.PendingDeletion, profile.Status);
        Assert.Equal(BaseTime, profile.DeletionRequestedAt);
        Assert.Equal(BaseTime.Add(gracePeriod), profile.DeletionGraceEndsAt);
        UserDeletionRequestedDomainEvent domainEvent = Assert.Single(profile.DomainEvents.OfType<UserDeletionRequestedDomainEvent>());
        Assert.Equal(profile.Id, domainEvent.UserId);
        Assert.Equal(BaseTime.Add(gracePeriod), domainEvent.GraceEndsAt);

        Result duplicate = profile.RequestDeletion(gracePeriod, clock);
        Assert.True(duplicate.IsFailure);
        Assert.Equal(UserProfileErrors.DeletionAlreadyRequested, duplicate.Error);
    }

    [Fact]
    public void Anonymize_RequiresElapsedGracePeriod_ClearsPii_AndBlocksFurtherMutations()
    {
        FakeTimeProvider clock = new(BaseTime);
        UserProfile profile = UserProfile.Register(
            "kc-sub-4",
            Email.Create("pii@orbit.eg").Value,
            "Sensitive Name",
            PhoneNumber.Create("+201012345678").Value,
            clock).Value;

        Result beforeRequest = profile.Anonymize(clock);
        Assert.True(beforeRequest.IsFailure);
        Assert.Equal(UserProfileErrors.DeletionNotRequested, beforeRequest.Error);

        profile.RequestDeletion(TimeSpan.FromDays(30), clock);
        profile.ClearDomainEvents();

        clock.Advance(TimeSpan.FromDays(29));
        Result tooEarly = profile.Anonymize(clock);
        Assert.True(tooEarly.IsFailure);
        Assert.Equal(UserProfileErrors.DeletionGracePeriodNotElapsed, tooEarly.Error);

        clock.Advance(TimeSpan.FromDays(1));
        Result anonymized = profile.Anonymize(clock);

        Assert.True(anonymized.IsSuccess);
        Assert.Equal(UserProfileStatus.Anonymized, profile.Status);
        Assert.Null(profile.Email);
        Assert.Null(profile.PhoneNumber);
        Assert.Null(profile.DisplayName);
        Assert.Equal(BaseTime.AddDays(30), profile.AnonymizedAt);
        Assert.Single(profile.DomainEvents.OfType<UserAnonymizedDomainEvent>());

        Assert.Equal(UserProfileErrors.AlreadyAnonymized, profile.Anonymize(clock).Error);
        Assert.Equal(UserProfileErrors.AlreadyAnonymized, profile.VerifyEmail(clock).Error);
        Assert.Equal(UserProfileErrors.AlreadyAnonymized, profile.RequestDeletion(TimeSpan.FromDays(1), clock).Error);
        Assert.Equal(UserProfileErrors.AlreadyAnonymized, profile.UpdatePhoneNumber(null).Error);
    }

    [Fact]
    public void UpdatePhoneNumber_UpdatesActiveProfile()
    {
        FakeTimeProvider clock = new(BaseTime);
        UserProfile profile = UserProfile.Register("kc-sub-5", Email.Create("phone@orbit.eg").Value, null, null, clock).Value;
        PhoneNumber newPhone = PhoneNumber.Create("+201112345678").Value;

        Result updated = profile.UpdatePhoneNumber(newPhone);

        Assert.True(updated.IsSuccess);
        Assert.Equal(newPhone, profile.PhoneNumber);
    }
}
