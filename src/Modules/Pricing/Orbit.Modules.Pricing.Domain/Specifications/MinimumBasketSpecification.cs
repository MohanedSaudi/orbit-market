using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Domain.Specifications;

internal sealed class MinimumBasketSpecification : IPricingSpecification
{
    private MinimumBasketSpecification(Guid storeId, Money minimumAmount)
    {
        StoreId = storeId;
        MinimumAmount = minimumAmount;
    }

    public Guid StoreId { get; }

    public Money MinimumAmount { get; }

    public static Result<MinimumBasketSpecification> Create(Guid storeId, Money minimumAmount)
    {
        ArgumentNullException.ThrowIfNull(minimumAmount);

        if (storeId == Guid.Empty)
        {
            return SpecificationErrors.InvalidStoreId;
        }

        return Result.Success(new MinimumBasketSpecification(storeId, minimumAmount));
    }

    public Result Evaluate(PricingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Currency != MinimumAmount.Currency)
        {
            return SpecificationErrors.CurrencyMismatch;
        }

        Result<Money> subtotal = context.VendorSubtotal(StoreId);
        if (subtotal.IsFailure)
        {
            return subtotal.Error;
        }

        return subtotal.Value.MinorUnits >= MinimumAmount.MinorUnits
            ? Result.Success()
            : SpecificationErrors.MinimumBasketNotMet;
    }
}
