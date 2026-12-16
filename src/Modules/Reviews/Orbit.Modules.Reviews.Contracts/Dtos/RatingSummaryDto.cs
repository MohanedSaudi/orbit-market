namespace Orbit.Modules.Reviews.Contracts.Dtos;

/// <summary>Aggregated rating metrics for published, non-deleted reviews of a product.</summary>
public sealed record ProductRatingSummaryDto(
    Guid ProductId,
    decimal AverageRating,
    int ReviewCount,
    int OneStarCount,
    int TwoStarCount,
    int ThreeStarCount,
    int FourStarCount,
    int FiveStarCount);
