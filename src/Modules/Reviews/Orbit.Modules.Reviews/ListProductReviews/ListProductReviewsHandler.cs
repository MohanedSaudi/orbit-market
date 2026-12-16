using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Reviews.ListProductReviews;

internal sealed class ListProductReviewsHandler(
    IProductReviewsReader reader,
    ILogger<ListProductReviewsHandler> logger)
    : IQueryHandler<ListProductReviewsRequest, ListProductReviewsResponse>
{
    public async Task<Result<ListProductReviewsResponse>> HandleAsync(
        ListProductReviewsRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = ReviewsTelemetry.ActivitySource.StartActivity("reviews.list_product_reviews");
        activity?.SetTag("orbit.reviews.product_id", request.ProductId);

        ListProductReviewsResponse response = await reader
            .GetApprovedAsync(request.ProductId, request.Page, request.PageSize, cancellationToken)
            .ConfigureAwait(false);

        ReviewsTelemetry.ProductReviewsListed(logger, response.Items.Count, request.ProductId);
        return Result.Success(response);
    }
}
