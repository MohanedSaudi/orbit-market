using FluentValidation;

namespace Orbit.Modules.Inventory.Application.FlashSales.GetFlashSale;

internal sealed class GetFlashSaleQueryValidator : AbstractValidator<GetFlashSaleQuery>
{
    public GetFlashSaleQueryValidator()
    {
        RuleFor(x => x.SkuId).NotEmpty();
    }
}
