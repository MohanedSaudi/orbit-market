using FluentValidation;

namespace Orbit.Modules.Reviews.ListProductReviews;

internal sealed class ListProductReviewsValidator : AbstractValidator<ListProductReviewsRequest>
{
    public const int MaxPageSize = 100;

    public ListProductReviewsValidator()
    {
        RuleFor(x => x.ProductId).NotEmpty();
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.PageSize).InclusiveBetween(1, MaxPageSize);
    }
}
