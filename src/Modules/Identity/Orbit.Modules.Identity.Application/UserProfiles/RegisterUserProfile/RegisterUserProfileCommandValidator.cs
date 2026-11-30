using FluentValidation;

using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.UserProfiles.RegisterUserProfile;

internal sealed class RegisterUserProfileCommandValidator : AbstractValidator<RegisterUserProfileCommand>
{
    public RegisterUserProfileCommandValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty()
            .WithErrorCode(UserProfileErrors.EmailRequired.Code)
            .MaximumLength(Email.MaxLength)
            .WithErrorCode(UserProfileErrors.EmailTooLong.Code)
            .Must(email => Email.Create(email).IsSuccess)
            .WithErrorCode(UserProfileErrors.EmailInvalidFormat.Code)
            .WithMessage(UserProfileErrors.EmailInvalidFormat.Description);

        When(x => !x.IsFromWebhook, () =>
        {
            RuleFor(x => x.Password)
                .NotEmpty()
                .WithErrorCode("Identity.Password.Required")
                .MinimumLength(8)
                .WithErrorCode("Identity.Password.TooShort")
                .MaximumLength(128)
                .WithErrorCode("Identity.Password.TooLong");
        });

        When(x => x.IsFromWebhook, () =>
        {
            RuleFor(x => x.KeycloakSubjectId)
                .NotEmpty()
                .WithErrorCode(UserProfileErrors.KeycloakSubjectRequired.Code)
                .MaximumLength(128);
        });

        When(x => !string.IsNullOrWhiteSpace(x.DisplayName), () =>
        {
            RuleFor(x => x.DisplayName!)
                .MaximumLength(200)
                .WithErrorCode("Identity.DisplayName.TooLong");
        });

        When(x => !string.IsNullOrWhiteSpace(x.PhoneNumber), () =>
        {
            RuleFor(x => x.PhoneNumber!)
                .Must(phone => PhoneNumber.Create(phone).IsSuccess)
                .WithErrorCode(UserProfileErrors.PhoneNumberInvalidFormat.Code)
                .WithMessage(UserProfileErrors.PhoneNumberInvalidFormat.Description);
        });
    }
}
