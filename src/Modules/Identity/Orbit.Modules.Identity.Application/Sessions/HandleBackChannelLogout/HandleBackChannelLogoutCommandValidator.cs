using FluentValidation;

namespace Orbit.Modules.Identity.Application.Sessions.HandleBackChannelLogout;

internal sealed class HandleBackChannelLogoutCommandValidator : AbstractValidator<HandleBackChannelLogoutCommand>
{
    public HandleBackChannelLogoutCommandValidator()
    {
        RuleFor(x => x)
            .Must(x => !string.IsNullOrWhiteSpace(x.KeycloakSessionId) || !string.IsNullOrWhiteSpace(x.KeycloakSubjectId))
            .WithErrorCode("Identity.Session.LogoutTargetRequired")
            .WithMessage("Either Keycloak session id (sid) or subject id (sub) is required.");
    }
}
