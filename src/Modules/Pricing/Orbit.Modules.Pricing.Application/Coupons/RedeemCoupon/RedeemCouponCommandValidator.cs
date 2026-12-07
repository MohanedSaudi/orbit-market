using FluentValidation;

using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Application.Coupons.RedeemCoupon;

internal sealed class RedeemCouponCommandValidator : AbstractValidator<RedeemCouponCommand>
{
    public RedeemCouponCommandValidator()
    {
        RuleFor(x => x.CouponId).NotEmpty();
        RuleFor(x => x.BuyerId).NotEmpty();
        RuleFor(x => x.OrderGroupId).NotEmpty();
        RuleFor(x => x.DiscountAmountMinorUnits).GreaterThanOrEqualTo(0);
        RuleFor(x => x.CurrencyCode)
            .NotEmpty()
            .Must(static code => !string.IsNullOrWhiteSpace(code) && Currency.FromCode(code).IsSuccess)
            .WithMessage("CurrencyCode must be a valid ISO-4217 currency.");
    }
}
