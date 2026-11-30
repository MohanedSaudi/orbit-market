using FluentValidation;

using Orbit.Modules.Identity.Domain.Roles;

namespace Orbit.Modules.Identity.Application.Roles.RevokeRole;

internal sealed class RevokeRoleCommandValidator : AbstractValidator<RevokeRoleCommand>
{
    public RevokeRoleCommandValidator()
    {
        RuleFor(x => x.UserId)
            .NotEmpty()
            .WithErrorCode("Identity.Role.UserIdRequired");

        RuleFor(x => x.RoleName)
            .NotEmpty()
            .WithErrorCode(RoleAssignmentErrors.RoleNameRequired.Code)
            .Must(role => RoleName.Create(role).IsSuccess)
            .WithErrorCode("Identity.Role.Unknown")
            .WithMessage("Role is not a supported Orbit role.");

        RuleFor(x => x.Reason)
            .NotEmpty()
            .WithErrorCode(RoleAssignmentErrors.RevocationReasonRequired.Code)
            .MaximumLength(500)
            .WithErrorCode("Identity.Role.RevocationReasonTooLong");
    }
}
