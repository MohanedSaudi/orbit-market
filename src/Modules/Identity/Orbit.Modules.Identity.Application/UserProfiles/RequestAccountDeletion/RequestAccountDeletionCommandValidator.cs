using FluentValidation;

namespace Orbit.Modules.Identity.Application.UserProfiles.RequestAccountDeletion;

internal sealed class RequestAccountDeletionCommandValidator : AbstractValidator<RequestAccountDeletionCommand>
{
    public RequestAccountDeletionCommandValidator()
    {
        RuleFor(x => x.ActorKeycloakSubjectId)
            .NotEmpty()
            .WithErrorCode("Identity.UserProfile.KeycloakSubjectRequired")
            .MaximumLength(128)
            .WithErrorCode("Identity.UserProfile.KeycloakSubjectTooLong");
    }
}
