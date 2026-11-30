using FluentValidation;

namespace Orbit.Modules.Identity.Application.Sessions.ListMySessions;

internal sealed class ListMySessionsQueryValidator : AbstractValidator<ListMySessionsQuery>
{
    public ListMySessionsQueryValidator()
    {
        RuleFor(x => x.KeycloakSubjectId)
            .NotEmpty()
            .WithErrorCode("Identity.Session.SubjectRequired");
    }
}
