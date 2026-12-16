using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Reviews.ListProductReviews;

internal sealed record ListProductReviewsRequest(
    Guid ProductId,
    int Page = 1,
    int PageSize = 20) : IQuery<ListProductReviewsResponse>;
