using FluentValidation;

namespace Orbit.Modules.Ads.Application.Auction.GetSponsoredSlots;

internal sealed class GetSponsoredSlotsQueryValidator : AbstractValidator<GetSponsoredSlotsQuery>
{
    public GetSponsoredSlotsQueryValidator()
    {
        RuleFor(x => x.MaxSlots).InclusiveBetween(1, 50);
        RuleFor(x => x.Query)
            .MaximumLength(200)
            .When(x => x.Query is not null);
        RuleFor(x => x.CategoryId)
            .NotEqual(Guid.Empty)
            .When(x => x.CategoryId.HasValue);
    }
}
