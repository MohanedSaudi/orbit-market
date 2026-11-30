using FluentValidation;

using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.UserProfiles.VerifyEmail;

internal sealed class VerifyEmailCommandValidator : AbstractValidator<VerifyEmailCommand>
{
    public VerifyEmailCommandValidator()
    {
        RuleFor(x => x.KeycloakSubjectId)
            .NotEmpty()
            .WithErrorCode(UserProfileErrors.KeycloakSubjectRequired.Code)
            .MaximumLength(128);
    }
}
