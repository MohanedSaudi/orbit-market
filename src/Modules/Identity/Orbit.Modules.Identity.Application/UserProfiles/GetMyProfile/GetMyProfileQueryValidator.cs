using FluentValidation;

using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.UserProfiles.GetMyProfile;

internal sealed class GetMyProfileQueryValidator : AbstractValidator<GetMyProfileQuery>
{
    public GetMyProfileQueryValidator()
    {
        RuleFor(x => x.KeycloakSubjectId)
            .NotEmpty()
            .WithErrorCode(UserProfileErrors.KeycloakSubjectRequired.Code)
            .MaximumLength(128);
    }
}
