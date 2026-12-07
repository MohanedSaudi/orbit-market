using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Pricing.Application.Coupons.UpdateCoupon;

internal sealed record UpdateCouponCommand(
    Guid CouponId,
    Guid ActorUserId,
    bool IsAdmin,
    decimal Percentage,
    long? FixedAmountMinorUnits,
    long? MaxDiscountMinorUnits,
    long? MinimumBasketMinorUnits,
    string CurrencyCode,
    int? GlobalCap,
    int PerUserLimit,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    bool IsStackable,
    bool AllowFlashSaleItems) : ICommand<CouponDto>;

internal sealed class UpdateCouponCommandValidator : AbstractValidator<UpdateCouponCommand>
{
    public UpdateCouponCommandValidator()
    {
        RuleFor(x => x.CouponId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
        RuleFor(x => x.PerUserLimit).GreaterThan(0);
        RuleFor(x => x.EndsAt).GreaterThan(x => x.StartsAt);
    }
}

internal sealed class UpdateCouponCommandHandler(
    ICouponRepository couponRepository,
    IVendorsApi vendorsApi,
    TimeProvider timeProvider) : ICommandHandler<UpdateCouponCommand, CouponDto>
{
    public async Task<Result<CouponDto>> HandleAsync(
        UpdateCouponCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Coupon? coupon = await couponRepository
            .GetByIdAsync(CouponId.From(request.CouponId), cancellationToken)
            .ConfigureAwait(false);
        if (coupon is null)
        {
            return CouponErrors.NotFound;
        }

        Result auth = await CouponMapper
            .EnsureStoreAuthorizationAsync(vendorsApi, coupon.StoreId, request.ActorUserId, request.IsAdmin, cancellationToken)
            .ConfigureAwait(false);
        if (auth.IsFailure)
        {
            return auth.Error;
        }

        var limitsResult = CouponMapper.ParseLimits(
            request.FixedAmountMinorUnits,
            request.MaxDiscountMinorUnits,
            request.MinimumBasketMinorUnits,
            request.CurrencyCode,
            request.GlobalCap,
            request.PerUserLimit,
            request.StartsAt,
            request.EndsAt);
        if (limitsResult.IsFailure)
        {
            return limitsResult.Error;
        }

        var (fixedAmount, maxDiscount, minBasket, cap, window) = limitsResult.Value;
        Result updated = coupon.Update(
            request.Percentage,
            fixedAmount,
            maxDiscount,
            minBasket,
            cap,
            window,
            request.IsStackable,
            request.AllowFlashSaleItems,
            timeProvider);
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        return Result.Success(CouponMapper.ToDto(coupon));
    }
}
