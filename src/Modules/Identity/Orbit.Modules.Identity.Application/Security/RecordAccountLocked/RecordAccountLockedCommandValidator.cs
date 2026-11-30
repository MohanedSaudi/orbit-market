using FluentValidation;

namespace Orbit.Modules.Identity.Application.Security.RecordAccountLocked;

internal sealed class RecordAccountLockedCommandValidator : AbstractValidator<RecordAccountLockedCommand>
{
    public RecordAccountLockedCommandValidator()
    {
        RuleFor(x => x.KeycloakSubjectId)
            .NotEmpty()
            .MaximumLength(128);

        RuleFor(x => x.Reason)
            .NotEmpty()
            .MaximumLength(500);

        RuleFor(x => x.IpAddress)
            .MaximumLength(64)
            .When(x => x.IpAddress is not null);
    }
}
