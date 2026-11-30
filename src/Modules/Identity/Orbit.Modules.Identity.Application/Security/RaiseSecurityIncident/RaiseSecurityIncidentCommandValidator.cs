using FluentValidation;

namespace Orbit.Modules.Identity.Application.Security.RaiseSecurityIncident;

internal sealed class RaiseSecurityIncidentCommandValidator : AbstractValidator<RaiseSecurityIncidentCommand>
{
    public RaiseSecurityIncidentCommandValidator()
    {
        RuleFor(x => x.KeycloakSubjectId)
            .NotEmpty()
            .MaximumLength(128);

        RuleFor(x => x.EventType)
            .NotEmpty()
            .MaximumLength(64);

        RuleFor(x => x.Severity)
            .IsInEnum();

        RuleFor(x => x.Summary)
            .NotEmpty()
            .MaximumLength(500);

        RuleFor(x => x.KeycloakSessionId)
            .MaximumLength(128)
            .When(x => x.KeycloakSessionId is not null);

        RuleFor(x => x.IpAddress)
            .MaximumLength(64)
            .When(x => x.IpAddress is not null);

        RuleFor(x => x.UserAgent)
            .MaximumLength(512)
            .When(x => x.UserAgent is not null);
    }
}
