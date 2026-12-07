using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Engine;

namespace Orbit.Modules.Pricing.Domain.Coupons;

internal sealed class Coupon : AggregateRoot<CouponId>
{
    public const int MaxCodeLength = 64;

    private Coupon()
    {
        Code = string.Empty;
        Cap = CouponCap.Create(null, 1).Value;
        EffectiveWindow = DateRange.Create(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(1)).Value;
    }

    private Coupon(
        CouponId id,
        Guid storeId,
        string code,
        CouponDiscountKind discountKind,
        decimal percentage,
        Money? fixedAmount,
        Money? maxDiscount,
        Money? minimumBasket,
        CouponCap cap,
        DateRange effectiveWindow,
        bool isStackable,
        bool allowFlashSaleItems,
        DateTimeOffset now)
        : base(id)
    {
        StoreId = storeId;
        Code = code;
        DiscountKind = discountKind;
        Percentage = percentage;
        FixedAmount = fixedAmount;
        MaxDiscount = maxDiscount;
        MinimumBasket = minimumBasket;
        Cap = cap;
        EffectiveWindow = effectiveWindow;
        IsStackable = isStackable;
        AllowFlashSaleItems = allowFlashSaleItems;
        IsActive = true;
        UsedCount = 0;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid StoreId { get; private set; }

    public string Code { get; private set; }

    public CouponDiscountKind DiscountKind { get; private set; }

    public decimal Percentage { get; private set; }

    public Money? FixedAmount { get; private set; }

    public Money? MaxDiscount { get; private set; }

    public Money? MinimumBasket { get; private set; }

    public CouponCap Cap { get; private set; }

    public DateRange EffectiveWindow { get; private set; }

    public int UsedCount { get; private set; }

    public bool IsActive { get; private set; }

    public bool IsStackable { get; private set; }

    public bool AllowFlashSaleItems { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<Coupon> CreatePercentage(
        Guid storeId,
        string code,
        decimal percentage,
        Money? maxDiscount,
        Money? minimumBasket,
        CouponCap cap,
        DateRange effectiveWindow,
        TimeProvider timeProvider,
        bool isStackable = true,
        bool allowFlashSaleItems = false)
    {
        ArgumentNullException.ThrowIfNull(cap);
        ArgumentNullException.ThrowIfNull(effectiveWindow);
        ArgumentNullException.ThrowIfNull(timeProvider);

        Result<string> normalizedCode = NormalizeCode(code);
        if (normalizedCode.IsFailure)
        {
            return normalizedCode.Error;
        }

        if (storeId == Guid.Empty || percentage <= 0m || percentage > 100m
            || (maxDiscount is not null && maxDiscount.IsZero)
            || (minimumBasket is not null && minimumBasket.IsZero))
        {
            return CouponErrors.InvalidCoupon;
        }

        if (maxDiscount is not null && minimumBasket is not null && maxDiscount.Currency != minimumBasket.Currency)
        {
            return CouponErrors.CurrencyMismatch;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        return Result.Success(new Coupon(
            CouponId.New(timeProvider),
            storeId,
            normalizedCode.Value,
            CouponDiscountKind.Percentage,
            percentage,
            fixedAmount: null,
            maxDiscount,
            minimumBasket,
            cap,
            effectiveWindow,
            isStackable,
            allowFlashSaleItems,
            now));
    }

    public static Result<Coupon> CreateFixedAmount(
        Guid storeId,
        string code,
        Money fixedAmount,
        Money? minimumBasket,
        CouponCap cap,
        DateRange effectiveWindow,
        TimeProvider timeProvider,
        bool isStackable = true,
        bool allowFlashSaleItems = false)
    {
        ArgumentNullException.ThrowIfNull(fixedAmount);
        ArgumentNullException.ThrowIfNull(cap);
        ArgumentNullException.ThrowIfNull(effectiveWindow);
        ArgumentNullException.ThrowIfNull(timeProvider);

        Result<string> normalizedCode = NormalizeCode(code);
        if (normalizedCode.IsFailure)
        {
            return normalizedCode.Error;
        }

        if (storeId == Guid.Empty || fixedAmount.IsZero
            || (minimumBasket is not null && minimumBasket.IsZero))
        {
            return CouponErrors.InvalidCoupon;
        }

        if (minimumBasket is not null && fixedAmount.Currency != minimumBasket.Currency)
        {
            return CouponErrors.CurrencyMismatch;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        return Result.Success(new Coupon(
            CouponId.New(timeProvider),
            storeId,
            normalizedCode.Value,
            CouponDiscountKind.FixedAmount,
            percentage: 0m,
            fixedAmount,
            maxDiscount: null,
            minimumBasket,
            cap,
            effectiveWindow,
            isStackable,
            allowFlashSaleItems,
            now));
    }

    public bool IsEffectiveAt(DateTimeOffset at) => EffectiveWindow.Contains(at);

    public Result Update(
        decimal percentage,
        Money? fixedAmount,
        Money? maxDiscount,
        Money? minimumBasket,
        CouponCap cap,
        DateRange effectiveWindow,
        bool isStackable,
        bool allowFlashSaleItems,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(cap);
        ArgumentNullException.ThrowIfNull(effectiveWindow);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if ((minimumBasket is not null && minimumBasket.IsZero)
            || (maxDiscount is not null && maxDiscount.IsZero)
            || (cap.GlobalCap.HasValue && cap.GlobalCap.Value < UsedCount))
        {
            return CouponErrors.InvalidCoupon;
        }

        if (DiscountKind == CouponDiscountKind.Percentage)
        {
            if (percentage is <= 0m or > 100m)
            {
                return CouponErrors.InvalidCoupon;
            }

            if (maxDiscount is not null && minimumBasket is not null && maxDiscount.Currency != minimumBasket.Currency)
            {
                return CouponErrors.CurrencyMismatch;
            }

            Percentage = percentage;
            FixedAmount = null;
            MaxDiscount = maxDiscount;
        }
        else
        {
            if (fixedAmount is null || fixedAmount.IsZero)
            {
                return CouponErrors.InvalidCoupon;
            }

            if (minimumBasket is not null && fixedAmount.Currency != minimumBasket.Currency)
            {
                return CouponErrors.CurrencyMismatch;
            }

            Percentage = 0m;
            FixedAmount = fixedAmount;
            MaxDiscount = null;
        }

        MinimumBasket = minimumBasket;
        Cap = cap;
        EffectiveWindow = effectiveWindow;
        IsStackable = isStackable;
        AllowFlashSaleItems = allowFlashSaleItems;
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    public void Activate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        IsActive = true;
        UpdatedAt = timeProvider.GetUtcNow();
    }

    public void Deactivate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        IsActive = false;
        UpdatedAt = timeProvider.GetUtcNow();
    }

    private static Result<string> NormalizeCode(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return CouponErrors.InvalidCode;
        }

        string trimmed = code.Trim().ToUpperInvariant();
        return trimmed.Length > MaxCodeLength ? CouponErrors.InvalidCode : Result.Success(trimmed);
    }
}
