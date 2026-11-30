using FluentValidation;

using Orbit.Modules.Identity.Domain.Roles;

namespace Orbit.Modules.Identity.Application.Roles.GrantRole;

internal sealed class GrantRoleCommandValidator : AbstractValidator<GrantRoleCommand>
{
    public GrantRoleCommandValidator()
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
    }
}
