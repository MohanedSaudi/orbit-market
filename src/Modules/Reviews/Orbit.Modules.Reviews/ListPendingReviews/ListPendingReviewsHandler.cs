using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Reviews.ListPendingReviews;

internal sealed class ListPendingReviewsHandler(
    IPendingReviewsReader reader,
    ILogger<ListPendingReviewsHandler> logger)
    : IQueryHandler<ListPendingReviewsRequest, ListPendingReviewsResponse>
{
    public async Task<Result<ListPendingReviewsResponse>> HandleAsync(
        ListPendingReviewsRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = ReviewsTelemetry.ActivitySource.StartActivity("reviews.list_pending_reviews");
        activity?.SetTag("orbit.reviews.page", request.Page);

        ListPendingReviewsResponse response = await reader
            .GetPendingAsync(request.Page, request.PageSize, cancellationToken)
            .ConfigureAwait(false);

        ReviewsTelemetry.PendingReviewsListed(logger, response.Items.Count, request.Page);
        return Result.Success(response);
    }
}
