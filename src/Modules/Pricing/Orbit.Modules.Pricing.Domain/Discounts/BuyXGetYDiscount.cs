using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Specifications;

namespace Orbit.Modules.Pricing.Domain.Discounts;

internal sealed class BuyXGetYDiscount : IDiscountStrategy
{
    private BuyXGetYDiscount(
        Guid storeId,
        int buyQuantity,
        int getQuantity,
        decimal discountPercentage,
        bool sameSkuOnly,
        IReadOnlySet<SkuId>? skuFilter,
        IReadOnlySet<Guid>? categoryFilter)
    {
        StoreId = storeId;
        BuyQuantity = buyQuantity;
        GetQuantity = getQuantity;
        DiscountPercentage = discountPercentage;
        SameSkuOnly = sameSkuOnly;
        SkuFilter = skuFilter;
        CategoryFilter = categoryFilter;
    }

    public Guid StoreId { get; }

    public int BuyQuantity { get; }

    public int GetQuantity { get; }

    public decimal DiscountPercentage { get; }

    public bool SameSkuOnly { get; }

    public IReadOnlySet<SkuId>? SkuFilter { get; }

    public IReadOnlySet<Guid>? CategoryFilter { get; }

    public static Result<BuyXGetYDiscount> BuyOneGetOneFree(
        Guid storeId,
        bool sameSkuOnly = false,
        IReadOnlySet<SkuId>? skuFilter = null,
        IReadOnlySet<Guid>? categoryFilter = null) =>
        Create(storeId, buyQuantity: 1, getQuantity: 1, discountPercentage: 100m, sameSkuOnly, skuFilter, categoryFilter);

    public static Result<BuyXGetYDiscount> SecondAtHalfPrice(
        Guid storeId,
        bool sameSkuOnly = false,
        IReadOnlySet<SkuId>? skuFilter = null,
        IReadOnlySet<Guid>? categoryFilter = null) =>
        Create(storeId, buyQuantity: 1, getQuantity: 1, discountPercentage: 50m, sameSkuOnly, skuFilter, categoryFilter);

    public static Result<BuyXGetYDiscount> Create(
        Guid storeId,
        int buyQuantity,
        int getQuantity,
        decimal discountPercentage,
        bool sameSkuOnly = false,
        IReadOnlySet<SkuId>? skuFilter = null,
        IReadOnlySet<Guid>? categoryFilter = null)
    {
        if (storeId == Guid.Empty)
        {
            return DiscountErrors.InvalidStoreId;
        }

        if (buyQuantity < 1 || getQuantity < 1)
        {
            return DiscountErrors.InvalidQuantity;
        }

        if (discountPercentage <= 0m || discountPercentage > 100m)
        {
            return DiscountErrors.InvalidPercentage;
        }

        return Result.Success(new BuyXGetYDiscount(
            storeId,
            buyQuantity,
            getQuantity,
            discountPercentage,
            sameSkuOnly,
            skuFilter,
            categoryFilter));
    }

    public Result<DiscountOutcome> Calculate(PricingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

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

        long groupSize = (long)BuyQuantity + GetQuantity;
        decimal rate = DiscountPercentage / 100m;

        if (SameSkuOnly)
        {
            return CalculatePerSku(eligible, groupSize, rate, context.Currency);
        }

        return CalculatePooled(eligible, groupSize, rate, context.Currency);
    }

    private Result<DiscountOutcome> CalculatePerSku(
        List<PricingLine> eligible,
        long groupSize,
        decimal rate,
        Currency currency)
    {
        List<LineDiscountAllocation> allocations = [];
        foreach (PricingLine line in eligible)
        {
            long groups = line.Quantity.Value / groupSize;
            if (groups == 0)
            {
                continue;
            }

            long discountedUnits = groups * GetQuantity;
            Result<Money> lineDiscount = ComputeDiscountForUnits(line.UnitPrice, discountedUnits, rate);
            if (lineDiscount.IsFailure)
            {
                return lineDiscount.Error;
            }

            if (!lineDiscount.Value.IsZero)
            {
                allocations.Add(new LineDiscountAllocation(line.SkuId, lineDiscount.Value));
            }
        }

        return DiscountOutcome.FromLineAllocations(allocations, currency);
    }

    private Result<DiscountOutcome> CalculatePooled(
        List<PricingLine> eligible,
        long groupSize,
        decimal rate,
        Currency currency)
    {
        long totalUnits = 0;
        List<(int Index, PricingLine Line)> indexed = new(eligible.Count);
        for (int i = 0; i < eligible.Count; i++)
        {
            totalUnits += eligible[i].Quantity.Value;
            indexed.Add((i, eligible[i]));
        }

        long groups = totalUnits / groupSize;
        if (groups == 0)
        {
            return Result.Success(DiscountOutcome.None(currency));
        }

        // Cheapest-first rule; on equal unit prices, later cart line receives the discount (spec §2.2).
        indexed.Sort((a, b) =>
        {
            int priceComparison = a.Line.UnitPrice.MinorUnits.CompareTo(b.Line.UnitPrice.MinorUnits);
            return priceComparison != 0 ? priceComparison : b.Index.CompareTo(a.Index);
        });

        long remaining = groups * GetQuantity;
        Money?[] discountByIndex = new Money?[eligible.Count];

        foreach ((int index, PricingLine line) in indexed)
        {
            if (remaining <= 0)
            {
                break;
            }

            long take = Math.Min(remaining, line.Quantity.Value);
            remaining -= take;

            Result<Money> lineDiscount = ComputeDiscountForUnits(line.UnitPrice, take, rate);
            if (lineDiscount.IsFailure)
            {
                return lineDiscount.Error;
            }

            if (!lineDiscount.Value.IsZero)
            {
                discountByIndex[index] = lineDiscount.Value;
            }
        }

        List<LineDiscountAllocation> allocations = [];
        for (int i = 0; i < eligible.Count; i++)
        {
            if (discountByIndex[i] is { } amount)
            {
                allocations.Add(new LineDiscountAllocation(eligible[i].SkuId, amount));
            }
        }

        return DiscountOutcome.FromLineAllocations(allocations, currency);
    }

    private static Result<Money> ComputeDiscountForUnits(Money unitPrice, long units, decimal rate)
    {
        Result<Money> unitDiscount = unitPrice.MultiplyBankers(rate);
        if (unitDiscount.IsFailure)
        {
            return unitDiscount.Error;
        }

        if (units > int.MaxValue)
        {
            return DiscountErrors.InvalidQuantity;
        }

        return unitDiscount.Value.Multiply((int)units);
    }
}
