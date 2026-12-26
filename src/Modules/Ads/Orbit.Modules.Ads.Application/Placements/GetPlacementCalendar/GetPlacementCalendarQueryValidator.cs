using FluentValidation;

namespace Orbit.Modules.Ads.Application.Placements.GetPlacementCalendar;

internal sealed class GetPlacementCalendarQueryValidator : AbstractValidator<GetPlacementCalendarQuery>
{
    public GetPlacementCalendarQueryValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty();
        RuleFor(x => x.SlotId).NotEmpty();
        RuleFor(x => x.To)
            .GreaterThan(x => x.From)
            .WithMessage("To must be strictly after From.");
    }
}
