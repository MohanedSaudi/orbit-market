using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Discounts;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Specifications;

namespace Orbit.Modules.Pricing.Domain.Engine;

internal enum PromotionStackingGroup { Exclusive = 0, Stackable = 1 }

internal enum PromotionStage { Item = 0, Basket = 1, Shipping = 2 }

internal enum CouponDiscountKind { Percentage = 0, FixedAmount = 1 }

internal enum AppliedDiscountSource { Promotion = 0, Coupon = 1 }

internal sealed record PromotionCandidate
{
    private PromotionCandidate(
        Guid promotionId, Guid storeId, string name, PromotionStage stage, PromotionStackingGroup stackingGroup,
        int priority, DateTimeOffset startsAt, IDiscountStrategy strategy, IPricingSpecification? specification, bool allowsCouponStacking)
    {
        PromotionId = promotionId;
        StoreId = storeId;
        Name = name;
        Stage = stage;
        StackingGroup = stackingGroup;
        Priority = priority;
        StartsAt = startsAt;
        Strategy = strategy;
        Specification = specification;
        AllowsCouponStacking = allowsCouponStacking;
    }

    public Guid PromotionId { get; }
    public Guid StoreId { get; }
    public string Name { get; }
    public PromotionStage Stage { get; }
    public PromotionStackingGroup StackingGroup { get; }
    public int Priority { get; }
    public DateTimeOffset StartsAt { get; }
    public IDiscountStrategy Strategy { get; }
    public IPricingSpecification? Specification { get; }
    public bool AllowsCouponStacking { get; }

    public static Result<PromotionCandidate> Create(
        Guid promotionId, Guid storeId, string name, PromotionStage stage, PromotionStackingGroup stackingGroup,
        int priority, DateTimeOffset startsAt, IDiscountStrategy strategy,
        IPricingSpecification? specification = null, bool allowsCouponStacking = true)
    {
        ArgumentNullException.ThrowIfNull(strategy);
        if (promotionId == Guid.Empty || storeId == Guid.Empty || string.IsNullOrWhiteSpace(name))
        {
            return PricingEngineErrors.InvalidPromotion;
        }

        if (strategy.StoreId != storeId)
        {
            return PricingEngineErrors.StoreMismatch;
        }

        return Result.Success(new PromotionCandidate(
            promotionId, storeId, name.Trim(), stage, stackingGroup, priority, startsAt, strategy, specification, allowsCouponStacking));
    }
}

internal sealed record CouponCandidate
{
    private CouponCandidate(
        Guid couponId, string code, Guid storeId, CouponDiscountKind discountKind, decimal percentage, Money? fixedAmount,
        Money? maxDiscount, Money? minimumBasket, IReadOnlySet<SkuId>? skuFilter, IReadOnlySet<Guid>? categoryFilter,
        IPricingSpecification? specification, bool isStackable, bool allowFlashSaleItems)
    {
        CouponId = couponId;
        Code = code;
        StoreId = storeId;
        DiscountKind = discountKind;
        Percentage = percentage;
        FixedAmount = fixedAmount;
        MaxDiscount = maxDiscount;
        MinimumBasket = minimumBasket;
        SkuFilter = skuFilter;
        CategoryFilter = categoryFilter;
        Specification = specification;
        IsStackable = isStackable;
        AllowFlashSaleItems = allowFlashSaleItems;
    }

    public Guid CouponId { get; }
    public string Code { get; }
    public Guid StoreId { get; }
    public CouponDiscountKind DiscountKind { get; }
    public decimal Percentage { get; }
    public Money? FixedAmount { get; }
    public Money? MaxDiscount { get; }
    public Money? MinimumBasket { get; }
    public IReadOnlySet<SkuId>? SkuFilter { get; }
    public IReadOnlySet<Guid>? CategoryFilter { get; }
    public IPricingSpecification? Specification { get; }
    public bool IsStackable { get; }
    public bool AllowFlashSaleItems { get; }

    public static Result<CouponCandidate> CreatePercentage(
        Guid couponId, string code, Guid storeId, decimal percentage, Money? maxDiscount = null, Money? minimumBasket = null,
        IReadOnlySet<SkuId>? skuFilter = null, IReadOnlySet<Guid>? categoryFilter = null, IPricingSpecification? specification = null,
        bool isStackable = true, bool allowFlashSaleItems = false)
    {
        if (couponId == Guid.Empty || storeId == Guid.Empty || string.IsNullOrWhiteSpace(code)
            || percentage <= 0m || percentage > 100m || (maxDiscount is not null && maxDiscount.IsZero))
        {
            return PricingEngineErrors.InvalidCoupon;
        }

        if (maxDiscount is not null && minimumBasket is not null && maxDiscount.Currency != minimumBasket.Currency)
        {
            return DiscountErrors.CurrencyMismatch;
        }

        return Result.Success(new CouponCandidate(
            couponId, code.Trim(), storeId, CouponDiscountKind.Percentage, percentage, null,
            maxDiscount, minimumBasket, skuFilter, categoryFilter, specification, isStackable, allowFlashSaleItems));
    }

    public static Result<CouponCandidate> CreateFixedAmount(
        Guid couponId, string code, Guid storeId, Money fixedAmount, Money? minimumBasket = null,
        IReadOnlySet<SkuId>? skuFilter = null, IReadOnlySet<Guid>? categoryFilter = null, IPricingSpecification? specification = null,
        bool isStackable = true, bool allowFlashSaleItems = false)
    {
        ArgumentNullException.ThrowIfNull(fixedAmount);
        if (couponId == Guid.Empty || storeId == Guid.Empty || string.IsNullOrWhiteSpace(code) || fixedAmount.IsZero)
        {
            return PricingEngineErrors.InvalidCoupon;
        }

        if (minimumBasket is not null && fixedAmount.Currency != minimumBasket.Currency)
        {
            return DiscountErrors.CurrencyMismatch;
        }

        return Result.Success(new CouponCandidate(
            couponId, code.Trim(), storeId, CouponDiscountKind.FixedAmount, 0m, fixedAmount,
            null, minimumBasket, skuFilter, categoryFilter, specification, isStackable, allowFlashSaleItems));
    }
}

internal sealed record PricingGuardrails
{
    private PricingGuardrails(decimal? maxDiscountPercentage, IReadOnlySet<Guid>? blockedCategoryIds)
    {
        MaxDiscountPercentage = maxDiscountPercentage;
        BlockedCategoryIds = blockedCategoryIds;
    }

    public static PricingGuardrails Default { get; } = new(70m, null);
    public static PricingGuardrails None { get; } = new(null, null);
    public decimal? MaxDiscountPercentage { get; }
    public IReadOnlySet<Guid>? BlockedCategoryIds { get; }

    public static Result<PricingGuardrails> Create(decimal? maxDiscountPercentage = 70m, IReadOnlySet<Guid>? blockedCategoryIds = null) =>
        maxDiscountPercentage is < 0m or > 100m
            ? PricingEngineErrors.InvalidMaxDiscountPercentage
            : Result.Success(new PricingGuardrails(maxDiscountPercentage, blockedCategoryIds));
}

internal sealed record PricingPromotionsRequest(
    IReadOnlyList<PromotionCandidate>? Promotions = null,
    IReadOnlyList<CouponCandidate>? Coupons = null,
    PricingGuardrails? Guardrails = null,
    bool IsFirstOrder = false,
    IReadOnlySet<string>? BuyerSegments = null);

internal sealed record AppliedDiscount(
    Guid SourceId, Guid StoreId, string NameOrCode, AppliedDiscountSource Source, PromotionStage? Stage,
    Money TotalGoodsDiscount, Money ShippingDiscount, IReadOnlyList<LineDiscountAllocation> LineAllocations,
    DiscountFunding Funding = DiscountFunding.Vendor);

internal sealed record CouponLineExclusion(SkuId SkuId, Error Reason);

internal static class PricingEngineErrors
{
    public static readonly Error MultipleCouponsNotAllowed = Error.Validation("Pricing.Engine.MultipleCouponsNotAllowed", "Only one coupon may be applied per order.");
    public static readonly Error CouponNotAllowedOnFlashSale = Error.Validation("Pricing.Engine.CouponNotAllowedOnFlashSale", "Flash-sale items do not accept coupons.");
    public static readonly Error CouponStackingNotAllowed = Error.Validation("Pricing.Engine.CouponStackingNotAllowed", "Coupon cannot be combined with the applied promotions.");
    public static readonly Error CouponMinimumBasketNotMet = Error.Validation("Pricing.Engine.CouponMinimumBasketNotMet", "Eligible discounted subtotal is below the coupon minimum basket.");
    public static readonly Error CouponNoEligibleItems = Error.Validation("Pricing.Engine.CouponNoEligibleItems", "No items in the cart are eligible for this coupon.");
    public static readonly Error InvalidMaxDiscountPercentage = Error.Validation("Pricing.Engine.InvalidMaxDiscountPercentage", "Maximum discount percentage must be between 0 and 100.");
    public static readonly Error InvalidPromotion = Error.Validation("Pricing.Engine.InvalidPromotion", "Promotion candidate configuration is invalid.");
    public static readonly Error InvalidCoupon = Error.Validation("Pricing.Engine.InvalidCoupon", "Coupon candidate configuration is invalid.");
    public static readonly Error StoreMismatch = Error.Validation("Pricing.Engine.StoreMismatch", "Promotion store ID must match its discount strategy store ID.");
    public static readonly Error InvalidFlashSalePrice = Error.Validation("Pricing.Engine.InvalidFlashSalePrice", "Flash-sale unit price must be positive and match the cart currency.");
    public static readonly Error InvalidPriceFloor = Error.Validation("Pricing.Engine.InvalidPriceFloor", "Price floor currency must match the cart currency.");
}
