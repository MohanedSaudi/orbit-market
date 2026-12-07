using FluentValidation;

namespace Orbit.Modules.Identity.Application.UserProfiles.AnonymizeUser;

internal sealed class AnonymizeUserCommandValidator : AbstractValidator<AnonymizeUserCommand>
{
    public AnonymizeUserCommandValidator()
    {
        RuleFor(x => x.UserId)
            .NotEmpty()
            .WithErrorCode("Identity.UserProfile.UserIdRequired");
    }
}
