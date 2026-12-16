using FluentValidation;

namespace Orbit.Modules.Reviews.GetRatingSummary;

internal sealed class GetRatingSummaryValidator : AbstractValidator<GetRatingSummaryRequest>
{
    public GetRatingSummaryValidator()
    {
        RuleFor(x => x.ProductId).NotEmpty();
    }
}
