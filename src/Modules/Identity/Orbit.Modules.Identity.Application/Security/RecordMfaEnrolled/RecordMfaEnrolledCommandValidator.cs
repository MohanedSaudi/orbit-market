using FluentValidation;

namespace Orbit.Modules.Identity.Application.Security.RecordMfaEnrolled;

internal sealed class RecordMfaEnrolledCommandValidator : AbstractValidator<RecordMfaEnrolledCommand>
{
    public RecordMfaEnrolledCommandValidator()
    {
        RuleFor(x => x.KeycloakSubjectId)
            .NotEmpty()
            .MaximumLength(128);

        RuleFor(x => x.FactorType)
            .NotEmpty()
            .MaximumLength(64);

        RuleFor(x => x.IpAddress)
            .MaximumLength(64)
            .When(x => x.IpAddress is not null);

        RuleFor(x => x.UserAgent)
            .MaximumLength(512)
            .When(x => x.UserAgent is not null);
    }
}
