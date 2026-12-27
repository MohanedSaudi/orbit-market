using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Pricing.Application.Coupons;

internal static class CouponMapper
{
    public static async Task<Result> EnsureStoreAuthorizationAsync(
        IVendorsApi vendorsApi,
        Guid storeId,
        Guid actorUserId,
        bool isAdmin,
        CancellationToken cancellationToken)
    {
        if (isAdmin)
        {
            return Result.Success();
        }

        bool isActive = await vendorsApi
            .IsStoreActiveAsync(storeId, cancellationToken)
            .ConfigureAwait(false);
        if (!isActive)
        {
            return CouponErrors.UnauthorizedStoreAction;
        }

        bool isMember = await vendorsApi
            .IsStoreMemberAsync(storeId, actorUserId, cancellationToken)
            .ConfigureAwait(false);

        return isMember ? Result.Success() : CouponErrors.UnauthorizedStoreAction;
    }

    public static Result<(Money? FixedAmount, Money? MaxDiscount, Money? MinimumBasket, CouponCap Cap, DateRange Window)>
        ParseLimits(
            long? fixedAmountMinorUnits,
            long? maxDiscountMinorUnits,
            long? minimumBasketMinorUnits,
            string currencyCode,
            int? globalCap,
            int perUserLimit,
            DateTimeOffset startsAt,
            DateTimeOffset endsAt)
    {
        Result<Currency> currencyResult = Currency.FromCode(currencyCode);
        if (currencyResult.IsFailure)
        {
            return currencyResult.Error;
        }

        Result<Money?> fixedResult = ToOptionalMoney(fixedAmountMinorUnits, currencyResult.Value);
        if (fixedResult.IsFailure)
        {
            return fixedResult.Error;
        }

        Result<Money?> maxResult = ToOptionalMoney(maxDiscountMinorUnits, currencyResult.Value);
        if (maxResult.IsFailure)
        {
            return maxResult.Error;
        }

        Result<Money?> minResult = ToOptionalMoney(minimumBasketMinorUnits, currencyResult.Value);
        if (minResult.IsFailure)
        {
            return minResult.Error;
        }

        Result<CouponCap> capResult = CouponCap.Create(globalCap, perUserLimit);
        if (capResult.IsFailure)
        {
            return capResult.Error;
        }

        Result<DateRange> windowResult = DateRange.Create(startsAt, endsAt);
        if (windowResult.IsFailure)
        {
            return windowResult.Error;
        }

        return Result.Success((fixedResult.Value, maxResult.Value, minResult.Value, capResult.Value, windowResult.Value));
    }

    private static Result<Money?> ToOptionalMoney(long? minorUnits, Currency currency)
    {
        if (!minorUnits.HasValue)
        {
            return Result.Success<Money?>(null);
        }

        Result<Money> money = Money.FromMinorUnits(minorUnits.Value, currency);
        return money.IsFailure ? money.Error : Result.Success<Money?>(money.Value);
    }

    public static CouponDto ToDto(Coupon coupon) =>
        new(
            coupon.Id.Value,
            coupon.StoreId,
            coupon.Code,
            coupon.DiscountKind.ToString(),
            coupon.Percentage,
            coupon.FixedAmount?.MinorUnits,
            coupon.MaxDiscount?.MinorUnits,
            coupon.MinimumBasket?.MinorUnits,
            (coupon.FixedAmount ?? coupon.MaxDiscount ?? coupon.MinimumBasket)?.Currency.Code ?? Currency.Egp.Code,
            coupon.Cap.GlobalCap,
            coupon.Cap.PerUserLimit,
            coupon.UsedCount,
            coupon.EffectiveWindow.Start,
            coupon.EffectiveWindow.End,
            coupon.IsStackable,
            coupon.AllowFlashSaleItems,
            coupon.IsActive,
            coupon.CreatedAt,
            coupon.UpdatedAt);
}
