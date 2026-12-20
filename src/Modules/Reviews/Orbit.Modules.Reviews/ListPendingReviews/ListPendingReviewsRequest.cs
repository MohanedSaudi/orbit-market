using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Reviews.ListPendingReviews;

internal sealed record ListPendingReviewsRequest(
    int Page = 1,
    int PageSize = 20) : IQuery<ListPendingReviewsResponse>;
