using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Specifications;

namespace Orbit.Modules.Pricing.Domain.Discounts;

internal enum FixedDiscountMode
{
    PerUnit = 0,
    PerOrder = 1,
}

internal sealed class FixedDiscount : IDiscountStrategy
{
    private FixedDiscount(
        Guid storeId,
        Money amountOff,
        FixedDiscountMode mode,
        Money? priceFloor,
        IReadOnlySet<SkuId>? skuFilter,
        IReadOnlySet<Guid>? categoryFilter)
    {
        StoreId = storeId;
        AmountOff = amountOff;
        Mode = mode;
        PriceFloor = priceFloor;
        SkuFilter = skuFilter;
        CategoryFilter = categoryFilter;
    }

    public Guid StoreId { get; }

    public Money AmountOff { get; }

    public FixedDiscountMode Mode { get; }

    public Money? PriceFloor { get; }

    public IReadOnlySet<SkuId>? SkuFilter { get; }

    public IReadOnlySet<Guid>? CategoryFilter { get; }

    public static Result<FixedDiscount> Create(
        Guid storeId,
        Money amountOff,
        FixedDiscountMode mode,
        Money? priceFloor = null,
        IReadOnlySet<SkuId>? skuFilter = null,
        IReadOnlySet<Guid>? categoryFilter = null)
    {
        ArgumentNullException.ThrowIfNull(amountOff);

        if (storeId == Guid.Empty)
        {
            return DiscountErrors.InvalidStoreId;
        }

        if (amountOff.IsZero)
        {
            return DiscountErrors.InvalidAmount;
        }

        if (priceFloor is not null && priceFloor.Currency != amountOff.Currency)
        {
            return DiscountErrors.CurrencyMismatch;
        }

        return Result.Success(new FixedDiscount(storeId, amountOff, mode, priceFloor, skuFilter, categoryFilter));
    }

    public Result<DiscountOutcome> Calculate(PricingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (AmountOff.Currency != context.Currency)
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

        return Mode == FixedDiscountMode.PerUnit
            ? CalculatePerUnit(eligible, context.Currency)
            : CalculatePerOrder(eligible, context.Currency);
    }

    private Result<DiscountOutcome> CalculatePerUnit(List<PricingLine> eligible, Currency currency)
    {
        List<LineDiscountAllocation> allocations = new(eligible.Count);
        foreach (PricingLine line in eligible)
        {
            long floorMinor = PriceFloor?.MinorUnits ?? 0L;
            long maxPerUnit = Math.Max(0L, line.UnitPrice.MinorUnits - floorMinor);
            long perUnit = Math.Min(AmountOff.MinorUnits, maxPerUnit);
            if (perUnit <= 0)
            {
                continue;
            }

            Result<Money> unitDiscount = Money.FromMinorUnits(perUnit, currency);
            if (unitDiscount.IsFailure)
            {
                return unitDiscount.Error;
            }

            Result<Money> lineDiscount = unitDiscount.Value.Multiply(line.Quantity);
            if (lineDiscount.IsFailure)
            {
                return lineDiscount.Error;
            }

            allocations.Add(new LineDiscountAllocation(line.SkuId, lineDiscount.Value));
        }

        return DiscountOutcome.FromLineAllocations(allocations, currency);
    }

    private Result<DiscountOutcome> CalculatePerOrder(List<PricingLine> eligible, Currency currency)
    {
        List<(SkuId SkuId, long Weight, long MaxCap)> capacities = new(eligible.Count);
        long totalCapacity = 0;

        foreach (PricingLine line in eligible)
        {
            Result<long> capacity = DiscountMath.LineFloorCapacityMinorUnits(line, PriceFloor);
            if (capacity.IsFailure)
            {
                return capacity.Error;
            }

            if (capacity.Value <= 0)
            {
                continue;
            }

            capacities.Add((line.SkuId, capacity.Value, capacity.Value));
            totalCapacity += capacity.Value;
        }

        if (totalCapacity == 0)
        {
            return Result.Success(DiscountOutcome.None(currency));
        }

        long effectiveMinor = Math.Min(AmountOff.MinorUnits, totalCapacity);
        Result<Money> effective = Money.FromMinorUnits(effectiveMinor, currency);
        return effective.IsFailure
            ? effective.Error
            : DiscountMath.AllocateCappedProRata(effective.Value, capacities);
    }
}
