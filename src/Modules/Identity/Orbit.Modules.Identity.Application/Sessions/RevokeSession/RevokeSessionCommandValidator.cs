using FluentValidation;

namespace Orbit.Modules.Identity.Application.Sessions.RevokeSession;

internal sealed class RevokeSessionCommandValidator : AbstractValidator<RevokeSessionCommand>
{
    public RevokeSessionCommandValidator()
    {
        RuleFor(x => x.ActorKeycloakSubjectId)
            .NotEmpty()
            .WithErrorCode("Identity.Session.SubjectRequired");

        RuleFor(x => x.SessionId)
            .NotEmpty()
            .WithErrorCode("Identity.Session.SessionIdRequired");

        RuleFor(x => x.Reason)
            .MaximumLength(256)
            .When(x => x.Reason is not null)
            .WithErrorCode("Identity.Session.RevocationReasonTooLong");
    }
}
