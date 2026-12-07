using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Specifications;

namespace Orbit.Modules.Pricing.Domain.Discounts;

internal sealed class FirstOrderDiscount : IDiscountStrategy
{
    private static readonly UserSegmentSpecification FirstOrderSpec = UserSegmentSpecification.FirstOrder();
    private readonly IDiscountStrategy _innerStrategy;

    private FirstOrderDiscount(IDiscountStrategy innerStrategy)
    {
        _innerStrategy = innerStrategy;
    }

    public Guid StoreId => _innerStrategy.StoreId;

    public static Result<FirstOrderDiscount> Create(IDiscountStrategy innerStrategy)
    {
        ArgumentNullException.ThrowIfNull(innerStrategy);
        return Result.Success(new FirstOrderDiscount(innerStrategy));
    }

    public static Result<FirstOrderDiscount> Percentage(
        Guid storeId,
        decimal percentage,
        Money? maxDiscount = null)
    {
        Result<PercentageDiscount> inner = PercentageDiscount.Create(storeId, percentage, maxDiscount: maxDiscount);
        return inner.IsFailure
            ? inner.Error
            : Result.Success(new FirstOrderDiscount(inner.Value));
    }

    public Result<DiscountOutcome> Calculate(PricingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!FirstOrderSpec.IsSatisfiedBy(context))
        {
            return Result.Success(DiscountOutcome.None(context.Currency));
        }

        return _innerStrategy.Calculate(context);
    }
}
