using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Discounts;

namespace Orbit.Modules.Pricing.Domain.Promotions;

internal enum PromotionDiscountKind
{
    Percentage = 0,
    FixedAmount = 1,
    BuyXGetY = 2,
    MultiBuy = 3,
    Threshold = 4,
    FreeShipping = 5,
}

internal sealed record PromotionRule
{
    private PromotionRule()
    {
        Currency = Currency.Egp;
        Funding = DiscountFunding.Vendor;
        TargetSkuIds = [];
    }

    private PromotionRule(
        PromotionDiscountKind discountKind,
        decimal percentage,
        long? amountMinorUnits,
        long? maxDiscountMinorUnits,
        long? minimumBasketMinorUnits,
        int? buyQuantity,
        int? getQuantity,
        Currency currency,
        DiscountFunding funding,
        IReadOnlyList<Guid> targetSkuIds)
    {
        DiscountKind = discountKind;
        Percentage = percentage;
        AmountMinorUnits = amountMinorUnits;
        MaxDiscountMinorUnits = maxDiscountMinorUnits;
        MinimumBasketMinorUnits = minimumBasketMinorUnits;
        BuyQuantity = buyQuantity;
        GetQuantity = getQuantity;
        Currency = currency;
        Funding = funding;
        TargetSkuIds = targetSkuIds;
    }

    public PromotionDiscountKind DiscountKind { get; private set; }

    public decimal Percentage { get; private set; }

    public long? AmountMinorUnits { get; private set; }

    public long? MaxDiscountMinorUnits { get; private set; }

    public long? MinimumBasketMinorUnits { get; private set; }

    public int? BuyQuantity { get; private set; }

    public int? GetQuantity { get; private set; }

    public Currency Currency { get; private set; }

    public DiscountFunding Funding { get; private set; }

    public IReadOnlyList<Guid> TargetSkuIds { get; private set; }

    public static PromotionRule Default(Currency currency) =>
        new(
            PromotionDiscountKind.Percentage,
            percentage: 10m,
            amountMinorUnits: null,
            maxDiscountMinorUnits: null,
            minimumBasketMinorUnits: null,
            buyQuantity: null,
            getQuantity: null,
            currency,
            DiscountFunding.Vendor,
            []);

    public static Result<PromotionRule> CreatePercentage(
        decimal percentage,
        Money? maxDiscount,
        Money? minimumBasket,
        Currency currency,
        DiscountFunding funding,
        IReadOnlyCollection<Guid>? targetSkuIds = null) =>
        Create(
            PromotionDiscountKind.Percentage,
            percentage,
            amountMinorUnits: null,
            maxDiscount?.MinorUnits,
            minimumBasket?.MinorUnits,
            buyQuantity: null,
            getQuantity: null,
            currency,
            funding,
            targetSkuIds);

    public static Result<PromotionRule> CreateBuyXGetY(
        int buyQuantity,
        int getQuantity,
        decimal getDiscountPercentage,
        Currency currency,
        DiscountFunding funding,
        IReadOnlyCollection<Guid>? targetSkuIds = null) =>
        Create(
            PromotionDiscountKind.BuyXGetY,
            getDiscountPercentage,
            amountMinorUnits: null,
            maxDiscountMinorUnits: null,
            minimumBasketMinorUnits: null,
            buyQuantity,
            getQuantity,
            currency,
            funding,
            targetSkuIds);

    public static Result<PromotionRule> Create(
        PromotionDiscountKind discountKind,
        decimal percentage,
        long? amountMinorUnits,
        long? maxDiscountMinorUnits,
        long? minimumBasketMinorUnits,
        int? buyQuantity,
        int? getQuantity,
        Currency currency,
        DiscountFunding funding,
        IReadOnlyCollection<Guid>? targetSkuIds = null)
    {
        ArgumentNullException.ThrowIfNull(currency);

        if (funding != DiscountFunding.Vendor)
        {
            return PromotionErrors.PlatformSubsidyNotPermitted;
        }

        if ((maxDiscountMinorUnits is <= 0) || (minimumBasketMinorUnits is <= 0))
        {
            return PromotionErrors.InvalidPromotion;
        }

        Result<IReadOnlyList<Guid>> normalizedSkus = NormalizeTargetSkus(targetSkuIds);
        if (normalizedSkus.IsFailure)
        {
            return normalizedSkus.Error;
        }

        if (!IsValidKindConfig(discountKind, percentage, amountMinorUnits, buyQuantity, getQuantity))
        {
            return PromotionErrors.InvalidPromotion;
        }

        return Result.Success(new PromotionRule(
            discountKind,
            percentage,
            amountMinorUnits,
            maxDiscountMinorUnits,
            minimumBasketMinorUnits,
            buyQuantity,
            getQuantity,
            currency,
            DiscountFunding.Vendor,
            normalizedSkus.Value));
    }

    private static bool IsValidKindConfig(
        PromotionDiscountKind kind,
        decimal percentage,
        long? amountMinorUnits,
        int? buyQuantity,
        int? getQuantity) =>
        kind switch
        {
            PromotionDiscountKind.Percentage => percentage is > 0m and <= 100m,
            PromotionDiscountKind.FixedAmount or PromotionDiscountKind.Threshold => amountMinorUnits is > 0,
            PromotionDiscountKind.BuyXGetY or PromotionDiscountKind.MultiBuy =>
                buyQuantity is > 0 && getQuantity is > 0 && percentage is > 0m and <= 100m,
            PromotionDiscountKind.FreeShipping => amountMinorUnits is null or > 0,
            _ => false,
        };

    private static Result<IReadOnlyList<Guid>> NormalizeTargetSkus(IReadOnlyCollection<Guid>? targetSkuIds)
    {
        if (targetSkuIds is null || targetSkuIds.Count == 0)
        {
            return Result.Success<IReadOnlyList<Guid>>([]);
        }

        List<Guid> normalized = new(targetSkuIds.Count);
        HashSet<Guid> seen = [];
        foreach (Guid skuId in targetSkuIds)
        {
            if (skuId == Guid.Empty)
            {
                return PromotionErrors.InvalidPromotion;
            }

            if (seen.Add(skuId))
            {
                normalized.Add(skuId);
            }
        }

        return Result.Success<IReadOnlyList<Guid>>(normalized);
    }
}
