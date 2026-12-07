using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Domain.Specifications;

internal sealed class DateWindowSpecification : IPricingSpecification
{
    private DateWindowSpecification(DateRange window)
    {
        Window = window;
    }

    public DateRange Window { get; }

    public static Result<DateWindowSpecification> Create(DateRange window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return Result.Success(new DateWindowSpecification(window));
    }

    public Result Evaluate(PricingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Window.Contains(context.EvaluatedAt)
            ? Result.Success()
            : SpecificationErrors.OutsideDateWindow;
    }
}
