namespace Orbit.Modules.Reviews.ListProductReviews;

internal sealed record ProductReviewItemResponse(
    Guid ReviewId,
    Guid ProductId,
    string AuthorDisplayName,
    bool IsAnonymized,
    int Rating,
    string Title,
    string Body,
    DateTimeOffset CreatedAtUtc);

internal sealed record ListProductReviewsResponse(
    Guid ProductId,
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<ProductReviewItemResponse> Items);
