using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Reviews.Persistence;

namespace Orbit.Modules.Reviews.ModerateReview;

internal sealed class ModerateReviewHandler(
    IReviewsRepository repository,
    TimeProvider timeProvider,
    ILogger<ModerateReviewHandler> logger)
    : ICommandHandler<ModerateReviewRequest, ModerateReviewResponse>
{
    public async Task<Result<ModerateReviewResponse>> HandleAsync(
        ModerateReviewRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = ReviewsTelemetry.ActivitySource.StartActivity("reviews.moderate");
        activity?.SetTag("orbit.reviews.review_id", request.ReviewId);
        activity?.SetTag("orbit.reviews.approve", request.Approve);

        Review? review = await repository
            .GetByIdAsync(ReviewId.From(request.ReviewId), cancellationToken)
            .ConfigureAwait(false);

        if (review is null)
        {
            return ReviewErrors.NotFound;
        }

        DateTimeOffset nowUtc = timeProvider.GetUtcNow();
        Result transition = request.Approve
            ? review.Approve(request.ModeratorUserId, nowUtc)
            : review.Reject(request.ModeratorUserId, request.Reason ?? string.Empty, nowUtc);

        if (transition.IsFailure)
        {
            return transition.Error;
        }

        Result saveResult = await repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (saveResult.IsFailure)
        {
            return saveResult.Error;
        }

        ReviewsTelemetry.RecordModerated(request.Approve ? "approved" : "rejected");
        ReviewsTelemetry.ReviewModerated(logger, review.Id.Value, review.Status, request.ModeratorUserId);

        return Result.Success(new ModerateReviewResponse(
            review.Id.Value,
            review.Status,
            review.ModeratedAtUtc ?? nowUtc));
    }
}
