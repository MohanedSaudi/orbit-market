using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Specifications;

namespace Orbit.Modules.Pricing.Domain.Discounts;

internal enum DiscountFunding
{
    Vendor = 0,
}

internal sealed record LineDiscountAllocation(SkuId SkuId, Money DiscountAmount);

internal sealed record DiscountOutcome(
    IReadOnlyList<LineDiscountAllocation> LineAllocations,
    Money ShippingDiscount,
    Money TotalGoodsDiscount,
    Money TotalDiscount,
    DiscountFunding Funding = DiscountFunding.Vendor)
{
    public static DiscountOutcome None(Currency currency)
    {
        Money zero = Money.Zero(currency);
        return new DiscountOutcome([], zero, zero, zero, DiscountFunding.Vendor);
    }

    public static DiscountOutcome FromShipping(Money shippingDiscount)
    {
        Money zero = Money.Zero(shippingDiscount.Currency);
        return new DiscountOutcome([], shippingDiscount, zero, shippingDiscount, DiscountFunding.Vendor);
    }

    public static Result<DiscountOutcome> FromLineAllocations(
        IReadOnlyList<LineDiscountAllocation> allocations,
        Currency currency)
    {
        Money totalGoods = Money.Zero(currency);
        foreach (LineDiscountAllocation allocation in allocations)
        {
            Result<Money> next = totalGoods.Add(allocation.DiscountAmount);
            if (next.IsFailure)
            {
                return next.Error;
            }

            totalGoods = next.Value;
        }

        return Result.Success(new DiscountOutcome(
            allocations,
            Money.Zero(currency),
            totalGoods,
            totalGoods,
            DiscountFunding.Vendor));
    }
}

internal interface IDiscountStrategy
{
    Guid StoreId { get; }

    Result<DiscountOutcome> Calculate(PricingContext context);
}

internal static class DiscountErrors
{
    public static readonly Error InvalidStoreId = Error.Validation(
        "Pricing.Discount.InvalidStoreId",
        "Store ID cannot be empty.");

    public static readonly Error InvalidPercentage = Error.Validation(
        "Pricing.Discount.InvalidPercentage",
        "Discount percentage must be greater than 0 and at most 100.");

    public static readonly Error InvalidAmount = Error.Validation(
        "Pricing.Discount.InvalidAmount",
        "Discount amount must be greater than zero.");

    public static readonly Error InvalidQuantity = Error.Validation(
        "Pricing.Discount.InvalidQuantity",
        "Discount quantity configuration is invalid.");

    public static readonly Error InvalidTiers = Error.Validation(
        "Pricing.Discount.InvalidTiers",
        "Quantity tiers must be non-empty, valid, and non-overlapping.");

    public static readonly Error InvalidBundle = Error.Validation(
        "Pricing.Discount.InvalidBundle",
        "Bundle must contain at least one unique SKU with positive required quantity.");

    public static readonly Error CurrencyMismatch = Error.Validation(
        "Pricing.Discount.CurrencyMismatch",
        "Discount currency does not match basket currency.");
}

internal static class DiscountMath
{
    public static Result<List<PricingLine>> FilterEligibleLines(
        PricingContext context,
        Guid storeId,
        IReadOnlySet<SkuId>? skuFilter,
        IReadOnlySet<Guid>? categoryFilter)
    {
        List<PricingLine> eligible = [];
        foreach (PricingLine line in context.Lines)
        {
            if (line.StoreId != storeId)
            {
                continue;
            }

            if (line.UnitPrice.Currency != context.Currency)
            {
                return DiscountErrors.CurrencyMismatch;
            }

            if (skuFilter is not null && !skuFilter.Contains(line.SkuId))
            {
                continue;
            }

            if (categoryFilter is not null && !categoryFilter.Contains(line.CategoryId))
            {
                continue;
            }

            eligible.Add(line);
        }

        return Result.Success(eligible);
    }

    public static Result<long> LineFloorCapacityMinorUnits(PricingLine line, Money? priceFloor)
    {
        Result<Money> gross = line.GrossAmount;
        if (gross.IsFailure)
        {
            return gross.Error;
        }

        if (priceFloor is null)
        {
            return Result.Success(gross.Value.MinorUnits);
        }

        if (priceFloor.Currency != line.UnitPrice.Currency)
        {
            return DiscountErrors.CurrencyMismatch;
        }

        Result<Money> floorTotal = priceFloor.Multiply(line.Quantity);
        if (floorTotal.IsFailure)
        {
            return floorTotal.Error;
        }

        long capacity = gross.Value.MinorUnits - floorTotal.Value.MinorUnits;
        return Result.Success(capacity > 0 ? capacity : 0L);
    }

    public static Result<DiscountOutcome> AllocateCappedProRata(
        Money totalDiscount,
        IReadOnlyList<(SkuId SkuId, long Weight, long MaxCap)> items)
    {
        Currency currency = totalDiscount.Currency;
        if (totalDiscount.IsZero || items.Count == 0)
        {
            return Result.Success(DiscountOutcome.None(currency));
        }

        long[] weights = new long[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            weights[i] = items[i].Weight;
        }

        Result<IReadOnlyList<Money>> rawAllocation = totalDiscount.AllocateProRata(weights);
        if (rawAllocation.IsFailure)
        {
            return rawAllocation.Error;
        }

        long[] amounts = new long[items.Count];
        long excess = 0;
        for (int i = 0; i < items.Count; i++)
        {
            long allocated = rawAllocation.Value[i].MinorUnits;
            long cap = items[i].MaxCap;
            if (allocated > cap)
            {
                amounts[i] = cap;
                excess += allocated - cap;
            }
            else
            {
                amounts[i] = allocated;
            }
        }

        for (int i = items.Count - 1; i >= 0 && excess > 0; i--)
        {
            long headroom = items[i].MaxCap - amounts[i];
            if (headroom <= 0)
            {
                continue;
            }

            long add = Math.Min(excess, headroom);
            amounts[i] += add;
            excess -= add;
        }

        List<LineDiscountAllocation> allocations = new(items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            if (amounts[i] <= 0)
            {
                continue;
            }

            Result<Money> lineMoney = Money.FromMinorUnits(amounts[i], currency);
            if (lineMoney.IsFailure)
            {
                return lineMoney.Error;
            }

            allocations.Add(new LineDiscountAllocation(items[i].SkuId, lineMoney.Value));
        }

        return DiscountOutcome.FromLineAllocations(allocations, currency);
    }
}
