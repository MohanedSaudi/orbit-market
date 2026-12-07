using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Specifications;

namespace Orbit.Modules.Pricing.Domain.Discounts;

internal sealed class FreeShippingDiscount : IDiscountStrategy
{
    private FreeShippingDiscount(Guid storeId, Money minimumSubtotal, Money? maxShippingDiscount)
    {
        StoreId = storeId;
        MinimumSubtotal = minimumSubtotal;
        MaxShippingDiscount = maxShippingDiscount;
    }

    public Guid StoreId { get; }

    public Money MinimumSubtotal { get; }

    public Money? MaxShippingDiscount { get; }

    public static Result<FreeShippingDiscount> Create(
        Guid storeId,
        Money minimumSubtotal,
        Money? maxShippingDiscount = null)
    {
        ArgumentNullException.ThrowIfNull(minimumSubtotal);

        if (storeId == Guid.Empty)
        {
            return DiscountErrors.InvalidStoreId;
        }

        if (maxShippingDiscount is not null && maxShippingDiscount.Currency != minimumSubtotal.Currency)
        {
            return DiscountErrors.CurrencyMismatch;
        }

        if (maxShippingDiscount is not null && maxShippingDiscount.IsZero)
        {
            return DiscountErrors.InvalidAmount;
        }

        return Result.Success(new FreeShippingDiscount(storeId, minimumSubtotal, maxShippingDiscount));
    }

    public Result<DiscountOutcome> Calculate(PricingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (MinimumSubtotal.Currency != context.Currency)
        {
            return DiscountErrors.CurrencyMismatch;
        }

        Result<Money> subtotal = context.VendorSubtotal(StoreId);
        if (subtotal.IsFailure)
        {
            return subtotal.Error;
        }

        if (subtotal.Value.MinorUnits < MinimumSubtotal.MinorUnits)
        {
            return Result.Success(DiscountOutcome.None(context.Currency));
        }

        Result<Money> shippingFee = context.VendorShippingFee(StoreId);
        if (shippingFee.IsFailure)
        {
            return shippingFee.Error;
        }

        if (shippingFee.Value.IsZero)
        {
            return Result.Success(DiscountOutcome.None(context.Currency));
        }

        long discountMinor = MaxShippingDiscount is not null
            ? Math.Min(shippingFee.Value.MinorUnits, MaxShippingDiscount.MinorUnits)
            : shippingFee.Value.MinorUnits;

        Result<Money> subsidy = Money.FromMinorUnits(discountMinor, context.Currency);
        return subsidy.IsFailure
            ? subsidy.Error
            : Result.Success(DiscountOutcome.FromShipping(subsidy.Value));
    }
}
