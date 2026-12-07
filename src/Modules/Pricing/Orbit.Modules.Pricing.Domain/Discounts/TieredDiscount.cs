using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Specifications;

namespace Orbit.Modules.Pricing.Domain.Discounts;

internal sealed record QuantityTier(int MinQuantity, decimal DiscountPercentage);

internal sealed class TieredDiscount : IDiscountStrategy
{
    private readonly IReadOnlyList<QuantityTier> _orderedTiers;

    private TieredDiscount(
        Guid storeId,
        IReadOnlyList<QuantityTier> orderedTiers,
        Money? priceFloor,
        IReadOnlySet<SkuId>? skuFilter,
        IReadOnlySet<Guid>? categoryFilter)
    {
        StoreId = storeId;
        _orderedTiers = orderedTiers;
        PriceFloor = priceFloor;
        SkuFilter = skuFilter;
        CategoryFilter = categoryFilter;
    }

    public Guid StoreId { get; }

    public IReadOnlyList<QuantityTier> Tiers => _orderedTiers;

    public Money? PriceFloor { get; }

    public IReadOnlySet<SkuId>? SkuFilter { get; }

    public IReadOnlySet<Guid>? CategoryFilter { get; }

    public static Result<TieredDiscount> Create(
        Guid storeId,
        IReadOnlyList<QuantityTier> tiers,
        Money? priceFloor = null,
        IReadOnlySet<SkuId>? skuFilter = null,
        IReadOnlySet<Guid>? categoryFilter = null)
    {
        ArgumentNullException.ThrowIfNull(tiers);

        if (storeId == Guid.Empty)
        {
            return DiscountErrors.InvalidStoreId;
        }

        if (tiers.Count == 0)
        {
            return DiscountErrors.InvalidTiers;
        }

        HashSet<int> seenThresholds = [];
        List<QuantityTier> sorted = new(tiers.Count);
        foreach (QuantityTier tier in tiers)
        {
            if (tier.MinQuantity < 1 || tier.DiscountPercentage <= 0m || tier.DiscountPercentage > 100m)
            {
                return DiscountErrors.InvalidTiers;
            }

            if (!seenThresholds.Add(tier.MinQuantity))
            {
                return DiscountErrors.InvalidTiers;
            }

            sorted.Add(tier);
        }

        sorted.Sort((a, b) => a.MinQuantity.CompareTo(b.MinQuantity));
        return Result.Success(new TieredDiscount(storeId, sorted, priceFloor, skuFilter, categoryFilter));
    }

    public Result<DiscountOutcome> Calculate(PricingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (PriceFloor is not null && PriceFloor.Currency != context.Currency)
        {
            return DiscountErrors.CurrencyMismatch;
        }

        Result<List<PricingLine>> eligibleResult = DiscountMath.FilterEligibleLines(context, StoreId, SkuFilter, CategoryFilter);
        if (eligibleResult.IsFailure)
        {
            return eligibleResult.Error;
        }

        List<PricingLine> eligible = eligibleResult.Value;
        if (eligible.Count == 0)
        {
            return Result.Success(DiscountOutcome.None(context.Currency));
        }

        long totalQuantity = 0;
        foreach (PricingLine line in eligible)
        {
            totalQuantity += line.Quantity.Value;
        }

        QuantityTier? matched = null;
        foreach (QuantityTier tier in _orderedTiers)
        {
            if (totalQuantity >= tier.MinQuantity)
            {
                matched = tier;
            }
            else
            {
                break;
            }
        }

        if (matched is null)
        {
            return Result.Success(DiscountOutcome.None(context.Currency));
        }

        Result<PercentageDiscount> delegateStrategy = PercentageDiscount.Create(
            StoreId,
            matched.DiscountPercentage,
            PriceFloor,
            maxDiscount: null,
            SkuFilter,
            CategoryFilter);

        return delegateStrategy.IsFailure
            ? delegateStrategy.Error
            : delegateStrategy.Value.Calculate(context);
    }
}
