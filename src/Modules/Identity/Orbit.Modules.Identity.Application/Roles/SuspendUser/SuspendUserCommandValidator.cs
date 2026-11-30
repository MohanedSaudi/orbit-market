using FluentValidation;

using Orbit.Modules.Identity.Domain.Roles;

namespace Orbit.Modules.Identity.Application.Roles.SuspendUser;

internal sealed class SuspendUserCommandValidator : AbstractValidator<SuspendUserCommand>
{
    public SuspendUserCommandValidator()
    {
        RuleFor(x => x.UserId)
            .NotEmpty()
            .WithErrorCode("Identity.Role.UserIdRequired");

        RuleFor(x => x.Reason)
            .NotEmpty()
            .WithErrorCode(RoleAssignmentErrors.SuspensionReasonRequired.Code)
            .MaximumLength(500)
            .WithErrorCode("Identity.Role.SuspensionReasonTooLong");
    }
}
