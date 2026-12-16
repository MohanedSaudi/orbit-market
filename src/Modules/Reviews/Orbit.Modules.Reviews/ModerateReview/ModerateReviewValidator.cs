using FluentValidation;

namespace Orbit.Modules.Reviews.ModerateReview;

internal sealed class ModerateReviewValidator : AbstractValidator<ModerateReviewRequest>
{
    public ModerateReviewValidator()
    {
        RuleFor(x => x.ReviewId).NotEmpty();
        RuleFor(x => x.ModeratorUserId).NotEmpty();
        RuleFor(x => x.Reason)
            .NotEmpty()
            .MaximumLength(Review.MaxModerationReasonLength)
            .When(x => !x.Approve);
        RuleFor(x => x.Reason)
            .MaximumLength(Review.MaxModerationReasonLength)
            .When(x => x.Reason is not null);
    }
}
