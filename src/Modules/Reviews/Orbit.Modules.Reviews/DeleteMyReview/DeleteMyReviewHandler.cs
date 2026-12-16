using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Reviews.Persistence;

namespace Orbit.Modules.Reviews.DeleteMyReview;

internal sealed class DeleteMyReviewHandler(
    IReviewsRepository repository,
    TimeProvider timeProvider,
    ILogger<DeleteMyReviewHandler> logger)
    : ICommandHandler<DeleteMyReviewRequest, DeleteMyReviewResponse>
{
    public async Task<Result<DeleteMyReviewResponse>> HandleAsync(
        DeleteMyReviewRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = ReviewsTelemetry.ActivitySource.StartActivity("reviews.delete_my_review");
        activity?.SetTag("orbit.reviews.review_id", request.ReviewId);

        Review? review = await repository
            .GetByIdAsync(ReviewId.From(request.ReviewId), cancellationToken)
            .ConfigureAwait(false);

        if (review is null)
        {
            return ReviewErrors.NotFound;
        }

        DateTimeOffset nowUtc = timeProvider.GetUtcNow();
        Result deleteResult = review.DeleteByAuthor(request.ActorUserId, nowUtc);
        if (deleteResult.IsFailure)
        {
            return deleteResult.Error;
        }

        Result saveResult = await repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (saveResult.IsFailure)
        {
            return saveResult.Error;
        }

        ReviewsTelemetry.ReviewsDeleted.Add(1);
        ReviewsTelemetry.ReviewDeleted(logger, review.Id.Value, request.ActorUserId);

        return Result.Success(new DeleteMyReviewResponse(review.Id.Value, review.DeletedAtUtc ?? nowUtc));
    }
}
