using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Specifications;

namespace Orbit.Modules.Pricing.Domain.Discounts;

internal sealed record BundleComponent(SkuId SkuId, int RequiredQuantity);

internal sealed class BundleDiscount : IDiscountStrategy
{
    private BundleDiscount(Guid storeId, IReadOnlyList<BundleComponent> components, Money bundlePrice)
    {
        StoreId = storeId;
        Components = components;
        BundlePrice = bundlePrice;
    }

    public Guid StoreId { get; }

    public IReadOnlyList<BundleComponent> Components { get; }

    public Money BundlePrice { get; }

    public static Result<BundleDiscount> Create(
        Guid storeId,
        IReadOnlyList<BundleComponent> components,
        Money bundlePrice)
    {
        ArgumentNullException.ThrowIfNull(components);
        ArgumentNullException.ThrowIfNull(bundlePrice);

        if (storeId == Guid.Empty)
        {
            return DiscountErrors.InvalidStoreId;
        }

        if (components.Count == 0)
        {
            return DiscountErrors.InvalidBundle;
        }

        if (bundlePrice.IsZero)
        {
            return DiscountErrors.InvalidAmount;
        }

        HashSet<SkuId> seenSkus = [];
        foreach (BundleComponent component in components)
        {
            if (component.RequiredQuantity < 1 || !seenSkus.Add(component.SkuId))
            {
                return DiscountErrors.InvalidBundle;
            }
        }

        return Result.Success(new BundleDiscount(storeId, [.. components], bundlePrice));
    }

    public Result<DiscountOutcome> Calculate(PricingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (BundlePrice.Currency != context.Currency)
        {
            return DiscountErrors.CurrencyMismatch;
        }

        Result<List<PricingLine>> storeLinesResult = DiscountMath.FilterEligibleLines(context, StoreId, null, null);
        if (storeLinesResult.IsFailure)
        {
            return storeLinesResult.Error;
        }

        Dictionary<SkuId, PricingLine> bySku = [];
        foreach (PricingLine line in storeLinesResult.Value)
        {
            bySku[line.SkuId] = line;
        }

        int bundleCount = int.MaxValue;
        foreach (BundleComponent component in Components)
        {
            if (!bySku.TryGetValue(component.SkuId, out PricingLine? line))
            {
                return Result.Success(DiscountOutcome.None(context.Currency));
            }

            int possible = line.Quantity.Value / component.RequiredQuantity;
            if (possible < bundleCount)
            {
                bundleCount = possible;
            }
        }

        if (bundleCount <= 0)
        {
            return Result.Success(DiscountOutcome.None(context.Currency));
        }

        long normalBundledTotal = 0;
        List<(SkuId SkuId, long Weight, long MaxCap)> weighted = new(Components.Count);

        foreach (BundleComponent component in Components)
        {
            PricingLine line = bySku[component.SkuId];
            int consumedUnits = bundleCount * component.RequiredQuantity;
            Result<Money> consumedGross = line.UnitPrice.Multiply(consumedUnits);
            if (consumedGross.IsFailure)
            {
                return consumedGross.Error;
            }

            normalBundledTotal += consumedGross.Value.MinorUnits;
            weighted.Add((component.SkuId, consumedGross.Value.MinorUnits, consumedGross.Value.MinorUnits));
        }

        Result<Money> totalBundlePrice = BundlePrice.Multiply(bundleCount);
        if (totalBundlePrice.IsFailure)
        {
            return totalBundlePrice.Error;
        }

        if (normalBundledTotal <= totalBundlePrice.Value.MinorUnits)
        {
            return Result.Success(DiscountOutcome.None(context.Currency));
        }

        Result<Money> discount = Money.FromMinorUnits(
            normalBundledTotal - totalBundlePrice.Value.MinorUnits,
            context.Currency);

        return discount.IsFailure
            ? discount.Error
            : DiscountMath.AllocateCappedProRata(discount.Value, weighted);
    }
}
