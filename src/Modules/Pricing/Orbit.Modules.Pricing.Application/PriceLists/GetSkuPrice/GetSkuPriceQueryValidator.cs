using FluentValidation;

namespace Orbit.Modules.Pricing.Application.PriceLists.GetSkuPrice;

internal sealed class GetSkuPriceQueryValidator : AbstractValidator<GetSkuPriceQuery>
{
    public GetSkuPriceQueryValidator()
    {
        RuleFor(x => x.SkuId).NotEmpty();
    }
}
