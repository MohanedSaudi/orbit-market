using FluentValidation;

namespace Orbit.Modules.Identity.Application.Security.RecordPasswordChanged;

internal sealed class RecordPasswordChangedCommandValidator : AbstractValidator<RecordPasswordChangedCommand>
{
    public RecordPasswordChangedCommandValidator()
    {
        RuleFor(x => x.KeycloakSubjectId)
            .NotEmpty()
            .MaximumLength(128);

        RuleFor(x => x.CurrentKeycloakSessionId)
            .MaximumLength(128)
            .When(x => x.CurrentKeycloakSessionId is not null);

        RuleFor(x => x.IpAddress)
            .MaximumLength(64)
            .When(x => x.IpAddress is not null);
    }
}
