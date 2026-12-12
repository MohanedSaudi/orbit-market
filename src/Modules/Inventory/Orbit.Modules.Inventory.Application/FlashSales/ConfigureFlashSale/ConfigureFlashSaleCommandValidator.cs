using FluentValidation;

using Orbit.Modules.Inventory.Domain.FlashSales;

namespace Orbit.Modules.Inventory.Application.FlashSales.ConfigureFlashSale;

internal sealed class ConfigureFlashSaleCommandValidator : AbstractValidator<ConfigureFlashSaleCommand>
{
    public ConfigureFlashSaleCommandValidator()
    {
        RuleFor(x => x.StockItemId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
        RuleFor(x => x.MaxPerBuyer).InclusiveBetween(1, PurchaseLimit.MaxAllowedPerBuyer);
        RuleFor(x => x.BucketCount).InclusiveBetween(FlashSaleRule.MinBucketCount, FlashSaleRule.MaxBucketCount);
        RuleFor(x => x.TotalAllocated)
            .GreaterThan(0)
            .GreaterThanOrEqualTo(x => x.BucketCount)
            .GreaterThanOrEqualTo(x => x.MaxPerBuyer);
        RuleFor(x => x.EndsAt)
            .GreaterThan(x => x.StartsAt)
            .WithMessage("Flash sale end time must be strictly after start time.");
    }
}
