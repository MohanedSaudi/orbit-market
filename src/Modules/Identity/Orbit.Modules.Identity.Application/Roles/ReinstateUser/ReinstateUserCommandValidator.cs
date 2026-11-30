using FluentValidation;

namespace Orbit.Modules.Identity.Application.Roles.ReinstateUser;

internal sealed class ReinstateUserCommandValidator : AbstractValidator<ReinstateUserCommand>
{
    public ReinstateUserCommandValidator()
    {
        RuleFor(x => x.UserId)
            .NotEmpty()
            .WithErrorCode("Identity.Role.UserIdRequired");
    }
}
