namespace Orbit.Modules.Reviews.DeleteMyReview;

internal sealed record DeleteMyReviewResponse(Guid ReviewId, DateTimeOffset DeletedAtUtc);
