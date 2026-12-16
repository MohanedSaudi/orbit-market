using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Reviews.Contracts.Dtos;

namespace Orbit.Modules.Reviews.GetRatingSummary;

internal sealed class GetRatingSummaryHandler(
    IRatingSummaryReader reader,
    ILogger<GetRatingSummaryHandler> logger)
    : IQueryHandler<GetRatingSummaryRequest, GetRatingSummaryResponse>
{
    public async Task<Result<GetRatingSummaryResponse>> HandleAsync(
        GetRatingSummaryRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = ReviewsTelemetry.ActivitySource.StartActivity("reviews.get_rating_summary");
        activity?.SetTag("orbit.reviews.product_id", request.ProductId);

        ProductRatingSummaryDto summary = await reader
            .GetSummaryAsync(request.ProductId, cancellationToken)
            .ConfigureAwait(false);

        ReviewsTelemetry.RatingSummaryServed(logger, request.ProductId, summary.AverageRating, summary.ReviewCount);

        return Result.Success(new GetRatingSummaryResponse(
            summary.ProductId,
            summary.AverageRating,
            summary.ReviewCount,
            summary.OneStarCount,
            summary.TwoStarCount,
            summary.ThreeStarCount,
            summary.FourStarCount,
            summary.FiveStarCount));
    }
}
