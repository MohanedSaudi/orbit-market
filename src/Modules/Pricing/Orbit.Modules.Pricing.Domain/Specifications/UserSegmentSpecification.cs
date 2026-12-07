using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Domain.Specifications;

internal sealed class UserSegmentSpecification : IPricingSpecification
{
    private readonly bool _requiresFirstOrder;
    private readonly string? _segment;

    private UserSegmentSpecification(bool requiresFirstOrder, string? segment)
    {
        _requiresFirstOrder = requiresFirstOrder;
        _segment = segment;
    }

    public static UserSegmentSpecification FirstOrder() => new(requiresFirstOrder: true, segment: null);

    public static Result<UserSegmentSpecification> ForSegment(string segment)
    {
        if (string.IsNullOrWhiteSpace(segment))
        {
            return SpecificationErrors.InvalidSegment;
        }

        return Result.Success(new UserSegmentSpecification(requiresFirstOrder: false, segment: segment.Trim()));
    }

    public Result Evaluate(PricingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (_requiresFirstOrder)
        {
            return context.IsFirstOrder
                ? Result.Success()
                : SpecificationErrors.FirstOrderRequired;
        }

        if (context.BuyerSegments is not null)
        {
            foreach (string candidate in context.BuyerSegments)
            {
                if (string.Equals(candidate, _segment, StringComparison.OrdinalIgnoreCase))
                {
                    return Result.Success();
                }
            }
        }

        return SpecificationErrors.UserSegmentNotEligible;
    }
}
