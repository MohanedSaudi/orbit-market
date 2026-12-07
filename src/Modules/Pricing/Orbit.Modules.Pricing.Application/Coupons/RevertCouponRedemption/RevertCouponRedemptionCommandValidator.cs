using FluentValidation;

namespace Orbit.Modules.Pricing.Application.Coupons.RevertCouponRedemption;

internal sealed class RevertCouponRedemptionCommandValidator : AbstractValidator<RevertCouponRedemptionCommand>
{
    public RevertCouponRedemptionCommandValidator()
    {
        RuleFor(x => x)
            .Must(static x => x.OrderGroupId != Guid.Empty || (x.RedemptionId.HasValue && x.RedemptionId.Value != Guid.Empty))
            .WithMessage("Either OrderGroupId or RedemptionId must be provided.");

        RuleFor(x => x.Reason)
            .NotEmpty()
            .MaximumLength(256);
    }
}
