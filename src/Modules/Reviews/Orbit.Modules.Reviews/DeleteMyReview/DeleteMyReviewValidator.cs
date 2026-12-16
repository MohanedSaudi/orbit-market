using FluentValidation;

namespace Orbit.Modules.Reviews.DeleteMyReview;

internal sealed class DeleteMyReviewValidator : AbstractValidator<DeleteMyReviewRequest>
{
    public DeleteMyReviewValidator()
    {
        RuleFor(x => x.ReviewId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
    }
}
