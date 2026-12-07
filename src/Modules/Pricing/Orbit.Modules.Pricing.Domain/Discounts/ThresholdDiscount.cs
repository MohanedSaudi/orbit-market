using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Specifications;

namespace Orbit.Modules.Pricing.Domain.Discounts;

internal sealed class ThresholdDiscount : IDiscountStrategy
{
    private ThresholdDiscount(
        Guid storeId,
        Money minimumSubtotal,
        Money discountAmount,
        IReadOnlySet<SkuId>? skuFilter,
        IReadOnlySet<Guid>? categoryFilter)
    {
        StoreId = storeId;
        MinimumSubtotal = minimumSubtotal;
        DiscountAmount = discountAmount;
        SkuFilter = skuFilter;
        CategoryFilter = categoryFilter;
    }

    public Guid StoreId { get; }

    public Money MinimumSubtotal { get; }

    public Money DiscountAmount { get; }

    public IReadOnlySet<SkuId>? SkuFilter { get; }

    public IReadOnlySet<Guid>? CategoryFilter { get; }

    public static Result<ThresholdDiscount> Create(
        Guid storeId,
        Money minimumSubtotal,
        Money discountAmount,
        IReadOnlySet<SkuId>? skuFilter = null,
        IReadOnlySet<Guid>? categoryFilter = null)
    {
        ArgumentNullException.ThrowIfNull(minimumSubtotal);
        ArgumentNullException.ThrowIfNull(discountAmount);

        if (storeId == Guid.Empty)
        {
            return DiscountErrors.InvalidStoreId;
        }

        if (minimumSubtotal.IsZero || discountAmount.IsZero)
        {
            return DiscountErrors.InvalidAmount;
        }

        if (minimumSubtotal.Currency != discountAmount.Currency)
        {
            return DiscountErrors.CurrencyMismatch;
        }

        return Result.Success(new ThresholdDiscount(storeId, minimumSubtotal, discountAmount, skuFilter, categoryFilter));
    }

    public Result<DiscountOutcome> Calculate(PricingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (MinimumSubtotal.Currency != context.Currency)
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

        List<(SkuId SkuId, long Weight, long MaxCap)> weighted = new(eligible.Count);
        long vendorSubtotal = 0;

        foreach (PricingLine line in eligible)
        {
            Result<Money> gross = line.GrossAmount;
            if (gross.IsFailure)
            {
                return gross.Error;
            }

            vendorSubtotal += gross.Value.MinorUnits;
            weighted.Add((line.SkuId, gross.Value.MinorUnits, gross.Value.MinorUnits));
        }

        if (vendorSubtotal < MinimumSubtotal.MinorUnits)
        {
            return Result.Success(DiscountOutcome.None(context.Currency));
        }

        long effectiveMinor = Math.Min(DiscountAmount.MinorUnits, vendorSubtotal);
        Result<Money> effective = Money.FromMinorUnits(effectiveMinor, context.Currency);
        return effective.IsFailure
            ? effective.Error
            : DiscountMath.AllocateCappedProRata(effective.Value, weighted);
    }
}
