using FluentValidation;

namespace Orbit.Modules.Reviews.CreateReview;

internal sealed class CreateReviewValidator : AbstractValidator<CreateReviewRequest>
{
    public CreateReviewValidator()
    {
        RuleFor(x => x.BuyerId).NotEmpty();
        RuleFor(x => x.OrderLineId).NotEmpty();
        RuleFor(x => x.Rating).InclusiveBetween(Review.MinRating, Review.MaxRating);
        RuleFor(x => x.Title)
            .MaximumLength(Review.MaxTitleLength)
            .When(x => x.Title is not null);
        RuleFor(x => x.Body)
            .NotEmpty()
            .MaximumLength(Review.MaxBodyLength);
        RuleFor(x => x.AuthorDisplayName)
            .MaximumLength(Review.MaxAuthorNameLength)
            .When(x => x.AuthorDisplayName is not null);
    }
}
