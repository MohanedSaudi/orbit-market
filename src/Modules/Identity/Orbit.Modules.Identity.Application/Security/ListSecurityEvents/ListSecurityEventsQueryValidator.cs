using FluentValidation;

namespace Orbit.Modules.Identity.Application.Security.ListSecurityEvents;

internal sealed class ListSecurityEventsQueryValidator : AbstractValidator<ListSecurityEventsQuery>
{
    public ListSecurityEventsQueryValidator()
    {
        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, 100);

        RuleFor(x => x.EventType)
            .MaximumLength(64)
            .When(x => x.EventType is not null);

        RuleFor(x => x.CursorId)
            .NotNull()
            .When(x => x.CursorOccurredAt.HasValue)
            .WithMessage("CursorId is required when CursorOccurredAt is specified.");

        RuleFor(x => x.CursorOccurredAt)
            .NotNull()
            .When(x => x.CursorId.HasValue)
            .WithMessage("CursorOccurredAt is required when CursorId is specified.");
    }
}
