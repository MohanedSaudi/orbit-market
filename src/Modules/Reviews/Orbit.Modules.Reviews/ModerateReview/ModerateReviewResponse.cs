namespace Orbit.Modules.Reviews.ModerateReview;

internal sealed record ModerateReviewResponse(
    Guid ReviewId,
    ReviewStatus Status,
    DateTimeOffset ModeratedAtUtc);
