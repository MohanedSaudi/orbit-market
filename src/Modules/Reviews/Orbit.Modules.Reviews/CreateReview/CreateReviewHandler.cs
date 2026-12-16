using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Reviews.Persistence;

namespace Orbit.Modules.Reviews.CreateReview;

internal sealed class CreateReviewHandler(
    IReviewsRepository repository,
    TimeProvider timeProvider,
    ILogger<CreateReviewHandler> logger)
    : ICommandHandler<CreateReviewRequest, CreateReviewResponse>
{
    public async Task<Result<CreateReviewResponse>> HandleAsync(
        CreateReviewRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = ReviewsTelemetry.ActivitySource.StartActivity("reviews.create");
        activity?.SetTag("orbit.reviews.order_line_id", request.OrderLineId);

        DeliveredOrderLine? deliveredLine = await repository
            .GetDeliveredOrderLineAsync(request.OrderLineId, cancellationToken)
            .ConfigureAwait(false);

        if (deliveredLine is null)
        {
            return ReviewErrors.VerifiedPurchaseRequired;
        }

        if (deliveredLine.BuyerId != request.BuyerId)
        {
            return ReviewErrors.Forbidden;
        }

        bool alreadyReviewed = await repository
            .ExistsForOrderLineAsync(request.OrderLineId, cancellationToken)
            .ConfigureAwait(false);
        if (alreadyReviewed)
        {
            return ReviewErrors.DuplicateOrderLineReview;
        }

        Result<Review> reviewResult = Review.Create(
            deliveredLine.OrderLineId,
            deliveredLine.SubOrderId,
            deliveredLine.ProductId,
            deliveredLine.VariantId,
            deliveredLine.StoreId,
            request.BuyerId,
            request.AuthorDisplayName,
            request.Rating,
            request.Title,
            request.Body,
            timeProvider);

        if (reviewResult.IsFailure)
        {
            return reviewResult.Error;
        }

        Review review = reviewResult.Value;
        await repository.AddReviewAsync(review, cancellationToken).ConfigureAwait(false);
        Result saveResult = await repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (saveResult.IsFailure)
        {
            return saveResult.Error;
        }

        activity?.SetTag("orbit.reviews.review_id", review.Id.Value);
        ReviewsTelemetry.RecordSubmitted(review.Rating);
        ReviewsTelemetry.ReviewSubmitted(logger, review.Id.Value, review.ProductId, review.OrderLineId, review.Rating);

        return Result.Success(new CreateReviewResponse(
            review.Id.Value,
            review.OrderLineId,
            review.ProductId,
            review.Status,
            review.CreatedAtUtc));
    }
}
