namespace Orbit.Modules.Reviews.GetRatingSummary;

internal sealed record GetRatingSummaryResponse(
    Guid ProductId,
    decimal AverageRating,
    int ReviewCount,
    int OneStarCount,
    int TwoStarCount,
    int ThreeStarCount,
    int FourStarCount,
    int FiveStarCount);
