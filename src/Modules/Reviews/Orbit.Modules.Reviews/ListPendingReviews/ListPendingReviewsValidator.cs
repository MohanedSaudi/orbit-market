using FluentValidation;

namespace Orbit.Modules.Reviews.ListPendingReviews;

internal sealed class ListPendingReviewsValidator : AbstractValidator<ListPendingReviewsRequest>
{
    public const int MaxPageSize = 100;

    public ListPendingReviewsValidator()
    {
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.PageSize).InclusiveBetween(1, MaxPageSize);
    }
}
