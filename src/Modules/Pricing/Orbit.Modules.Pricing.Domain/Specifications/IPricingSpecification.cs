using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Domain.Specifications;

internal interface IPricingSpecification
{
    Result Evaluate(PricingContext context);
}

internal static class SpecificationErrors
{
    public static readonly Error InvalidStoreId = Error.Validation(
        "Pricing.Specification.InvalidStoreId",
        "Store ID cannot be empty.");

    public static readonly Error InvalidCategories = Error.Validation(
        "Pricing.Specification.InvalidCategories",
        "At least one non-empty category ID is required.");

    public static readonly Error InvalidSegment = Error.Validation(
        "Pricing.Specification.InvalidSegment",
        "Buyer segment name is required.");

    public static readonly Error OutsideDateWindow = Error.Validation(
        "Pricing.Specification.OutsideDateWindow",
        "Promotion is not active at the current time.");

    public static readonly Error MinimumBasketNotMet = Error.Validation(
        "Pricing.Specification.MinimumBasketNotMet",
        "Vendor basket subtotal is below the required minimum.");

    public static readonly Error CurrencyMismatch = Error.Validation(
        "Pricing.Specification.CurrencyMismatch",
        "Basket currency does not match specification currency.");

    public static readonly Error CategoryNotEligible = Error.Validation(
        "Pricing.Specification.CategoryNotEligible",
        "No eligible items match the required category.");

    public static readonly Error UserSegmentNotEligible = Error.Validation(
        "Pricing.Specification.UserSegmentNotEligible",
        "Buyer is not in the required segment.");

    public static readonly Error FirstOrderRequired = Error.Validation(
        "Pricing.Specification.FirstOrderRequired",
        "Promotion is valid for a buyer's first order only.");

    public static readonly Error NegatedSpecificationFailed = Error.Validation(
        "Pricing.Specification.NegatedSpecificationFailed",
        "Basket matched an excluded condition.");
}

internal static class PricingSpecificationExtensions
{
    public static bool IsSatisfiedBy(this IPricingSpecification specification, PricingContext context)
    {
        ArgumentNullException.ThrowIfNull(specification);
        return specification.Evaluate(context).IsSuccess;
    }

    public static IPricingSpecification And(this IPricingSpecification left, IPricingSpecification right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new AndPricingSpecification(left, right);
    }

    public static IPricingSpecification Or(this IPricingSpecification left, IPricingSpecification right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new OrPricingSpecification(left, right);
    }

    public static IPricingSpecification Not(this IPricingSpecification inner, Error? failureError = null)
    {
        ArgumentNullException.ThrowIfNull(inner);
        return new NotPricingSpecification(inner, failureError ?? SpecificationErrors.NegatedSpecificationFailed);
    }
}

internal sealed class AndPricingSpecification(IPricingSpecification left, IPricingSpecification right)
    : IPricingSpecification
{
    public Result Evaluate(PricingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Result leftResult = left.Evaluate(context);
        return leftResult.IsFailure ? leftResult : right.Evaluate(context);
    }
}

internal sealed class OrPricingSpecification(IPricingSpecification left, IPricingSpecification right)
    : IPricingSpecification
{
    public Result Evaluate(PricingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Result leftResult = left.Evaluate(context);
        return leftResult.IsSuccess ? leftResult : right.Evaluate(context);
    }
}

internal sealed class NotPricingSpecification(IPricingSpecification inner, Error failureError)
    : IPricingSpecification
{
    public Result Evaluate(PricingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return inner.Evaluate(context).IsFailure ? Result.Success() : Result.Failure(failureError);
    }
}
