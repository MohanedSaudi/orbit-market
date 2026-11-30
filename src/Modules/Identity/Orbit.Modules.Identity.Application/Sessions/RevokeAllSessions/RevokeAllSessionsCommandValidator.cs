using FluentValidation;

namespace Orbit.Modules.Identity.Application.Sessions.RevokeAllSessions;

internal sealed class RevokeAllSessionsCommandValidator : AbstractValidator<RevokeAllSessionsCommand>
{
    public RevokeAllSessionsCommandValidator()
    {
        RuleFor(x => x.ActorKeycloakSubjectId)
            .NotEmpty()
            .WithErrorCode("Identity.Session.SubjectRequired");

        RuleFor(x => x.Reason)
            .MaximumLength(256)
            .When(x => x.Reason is not null)
            .WithErrorCode("Identity.Session.RevocationReasonTooLong");
    }
}
