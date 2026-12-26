using FluentValidation;

using Orbit.Modules.Ads.Domain.Placements;

namespace Orbit.Modules.Ads.Application.Placements.GetActivePlacements;

internal sealed class GetActivePlacementsQueryValidator : AbstractValidator<GetActivePlacementsQuery>
{
    public GetActivePlacementsQueryValidator()
    {
        RuleFor(x => x.SlotCode)
            .NotEmpty()
            .MaximumLength(PlacementSlot.MaxCodeLength);
    }
}
