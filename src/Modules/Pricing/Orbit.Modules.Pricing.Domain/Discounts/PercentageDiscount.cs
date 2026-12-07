using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Specifications;

namespace Orbit.Modules.Pricing.Domain.Discounts;

internal sealed class PercentageDiscount : IDiscountStrategy
{
    private PercentageDiscount(
        Guid storeId,
        decimal percentage,
        Money? priceFloor,
        Money? maxDiscount,
        IReadOnlySet<SkuId>? skuFilter,
        IReadOnlySet<Guid>? categoryFilter)
    {
        StoreId = storeId;
        Percentage = percentage;
        PriceFloor = priceFloor;
        MaxDiscount = maxDiscount;
        SkuFilter = skuFilter;
        CategoryFilter = categoryFilter;
    }

    public Guid StoreId { get; }

    public decimal Percentage { get; }

    public Money? PriceFloor { get; }

    public Money? MaxDiscount { get; }

    public IReadOnlySet<SkuId>? SkuFilter { get; }

    public IReadOnlySet<Guid>? CategoryFilter { get; }

    public static Result<PercentageDiscount> Create(
        Guid storeId,
        decimal percentage,
        Money? priceFloor = null,
        Money? maxDiscount = null,
        IReadOnlySet<SkuId>? skuFilter = null,
        IReadOnlySet<Guid>? categoryFilter = null)
    {
        if (storeId == Guid.Empty)
        {
            return DiscountErrors.InvalidStoreId;
        }

        if (percentage <= 0m || percentage > 100m)
        {
            return DiscountErrors.InvalidPercentage;
        }

        if (maxDiscount is not null && maxDiscount.IsZero)
        {
            return DiscountErrors.InvalidAmount;
        }

        if (priceFloor is not null && maxDiscount is not null && priceFloor.Currency != maxDiscount.Currency)
        {
            return DiscountErrors.CurrencyMismatch;
        }

        return Result.Success(new PercentageDiscount(storeId, percentage, priceFloor, maxDiscount, skuFilter, categoryFilter));
    }

    public Result<DiscountOutcome> Calculate(PricingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if ((PriceFloor is not null && PriceFloor.Currency != context.Currency)
            || (MaxDiscount is not null && MaxDiscount.Currency != context.Currency))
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

        decimal rate = Percentage / 100m;
        List<(SkuId SkuId, long Weight, long MaxCap)> discountedLines = new(eligible.Count);
        long totalRaw = 0;

        foreach (PricingLine line in eligible)
        {
            Result<Money> gross = line.GrossAmount;
            if (gross.IsFailure)
            {
                return gross.Error;
            }

            Result<long> capacity = DiscountMath.LineFloorCapacityMinorUnits(line, PriceFloor);
            if (capacity.IsFailure)
            {
                return capacity.Error;
            }

            Result<Money> raw = gross.Value.MultiplyBankers(rate);
            if (raw.IsFailure)
            {
                return raw.Error;
            }

            long lineDiscount = Math.Min(raw.Value.MinorUnits, capacity.Value);
            if (lineDiscount <= 0)
            {
                continue;
            }

            discountedLines.Add((line.SkuId, lineDiscount, capacity.Value));
            totalRaw += lineDiscount;
        }

        if (totalRaw == 0)
        {
            return Result.Success(DiscountOutcome.None(context.Currency));
        }

        long effectiveTotal = MaxDiscount is not null
            ? Math.Min(totalRaw, MaxDiscount.MinorUnits)
            : totalRaw;

        if (effectiveTotal == totalRaw)
        {
            List<LineDiscountAllocation> direct = new(discountedLines.Count);
            foreach ((SkuId skuId, long amount, _) in discountedLines)
            {
                Result<Money> money = Money.FromMinorUnits(amount, context.Currency);
                if (money.IsFailure)
                {
                    return money.Error;
                }

                direct.Add(new LineDiscountAllocation(skuId, money.Value));
            }

            return DiscountOutcome.FromLineAllocations(direct, context.Currency);
        }

        Result<Money> cappedTotal = Money.FromMinorUnits(effectiveTotal, context.Currency);
        return cappedTotal.IsFailure
            ? cappedTotal.Error
            : DiscountMath.AllocateCappedProRata(cappedTotal.Value, discountedLines);
    }
}
