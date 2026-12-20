namespace Orbit.Modules.Reviews.ListPendingReviews;

internal sealed record PendingReviewItemResponse(
    Guid ReviewId,
    Guid ProductId,
    string AuthorDisplayName,
    int Rating,
    string Title,
    string Body,
    DateTimeOffset CreatedAtUtc);

internal sealed record ListPendingReviewsResponse(
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<PendingReviewItemResponse> Items);
