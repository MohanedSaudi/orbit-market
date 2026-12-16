namespace Orbit.Modules.Reviews.CreateReview;

internal sealed record CreateReviewResponse(
    Guid ReviewId,
    Guid OrderLineId,
    Guid ProductId,
    ReviewStatus Status,
    DateTimeOffset CreatedAtUtc);
