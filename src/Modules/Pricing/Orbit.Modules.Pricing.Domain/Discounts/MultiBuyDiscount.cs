using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Specifications;

namespace Orbit.Modules.Pricing.Domain.Discounts;

internal sealed class MultiBuyDiscount : IDiscountStrategy
{
    private MultiBuyDiscount(
        Guid storeId,
        int requiredQuantity,
        Money groupPrice,
        IReadOnlySet<SkuId>? skuFilter,
        IReadOnlySet<Guid>? categoryFilter)
    {
        StoreId = storeId;
        RequiredQuantity = requiredQuantity;
        GroupPrice = groupPrice;
        SkuFilter = skuFilter;
        CategoryFilter = categoryFilter;
    }

    public Guid StoreId { get; }

    public int RequiredQuantity { get; }

    public Money GroupPrice { get; }

    public IReadOnlySet<SkuId>? SkuFilter { get; }

    public IReadOnlySet<Guid>? CategoryFilter { get; }

    public static Result<MultiBuyDiscount> Create(
        Guid storeId,
        int requiredQuantity,
        Money groupPrice,
        IReadOnlySet<SkuId>? skuFilter = null,
        IReadOnlySet<Guid>? categoryFilter = null)
    {
        ArgumentNullException.ThrowIfNull(groupPrice);

        if (storeId == Guid.Empty)
        {
            return DiscountErrors.InvalidStoreId;
        }

        if (requiredQuantity < 2)
        {
            return DiscountErrors.InvalidQuantity;
        }

        if (groupPrice.IsZero)
        {
            return DiscountErrors.InvalidAmount;
        }

        return Result.Success(new MultiBuyDiscount(storeId, requiredQuantity, groupPrice, skuFilter, categoryFilter));
    }

    public Result<DiscountOutcome> Calculate(PricingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (GroupPrice.Currency != context.Currency)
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

        long totalUnits = 0;
        List<(int Index, PricingLine Line)> indexed = new(eligible.Count);
        for (int i = 0; i < eligible.Count; i++)
        {
            totalUnits += eligible[i].Quantity.Value;
            indexed.Add((i, eligible[i]));
        }

        long groups = totalUnits / RequiredQuantity;
        if (groups == 0)
        {
            return Result.Success(DiscountOutcome.None(context.Currency));
        }

        // Select cheapest full-group units (vendor-protective cheapest-first rule); remaining items stay at normal price.
        indexed.Sort((a, b) =>
        {
            int priceComparison = a.Line.UnitPrice.MinorUnits.CompareTo(b.Line.UnitPrice.MinorUnits);
            return priceComparison != 0 ? priceComparison : b.Index.CompareTo(a.Index);
        });

        long remaining = groups * RequiredQuantity;
        long[] selectedGrossByIndex = new long[eligible.Count];
        long normalSelectedTotal = 0;

        foreach ((int index, PricingLine line) in indexed)
        {
            if (remaining <= 0)
            {
                break;
            }

            long take = Math.Min(remaining, line.Quantity.Value);
            remaining -= take;

            long selectedGross = line.UnitPrice.MinorUnits * take;
            selectedGrossByIndex[index] = selectedGross;
            normalSelectedTotal += selectedGross;
        }

        long bundleTotal = GroupPrice.MinorUnits * groups;
        if (normalSelectedTotal <= bundleTotal)
        {
            return Result.Success(DiscountOutcome.None(context.Currency));
        }

        Result<Money> totalDiscount = Money.FromMinorUnits(normalSelectedTotal - bundleTotal, context.Currency);
        if (totalDiscount.IsFailure)
        {
            return totalDiscount.Error;
        }

        List<(SkuId SkuId, long Weight, long MaxCap)> weighted = [];
        for (int i = 0; i < eligible.Count; i++)
        {
            if (selectedGrossByIndex[i] > 0)
            {
                weighted.Add((eligible[i].SkuId, selectedGrossByIndex[i], selectedGrossByIndex[i]));
            }
        }

        return DiscountMath.AllocateCappedProRata(totalDiscount.Value, weighted);
    }
}
