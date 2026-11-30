using FluentValidation;

namespace Orbit.Modules.Identity.Application.Roles.GetUserRoles;

internal sealed class GetUserRolesQueryValidator : AbstractValidator<GetUserRolesQuery>
{
    public GetUserRolesQueryValidator()
    {
        RuleFor(x => x.UserId)
            .NotEmpty()
            .WithErrorCode("Identity.Role.UserIdRequired");
    }
}
