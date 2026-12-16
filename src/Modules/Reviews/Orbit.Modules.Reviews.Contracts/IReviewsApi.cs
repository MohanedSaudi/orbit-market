using Orbit.Modules.Reviews.Contracts.Dtos;

namespace Orbit.Modules.Reviews.Contracts;

/// <summary>Public synchronous API exposed by the Reviews module.</summary>
public interface IReviewsApi
{
    Task<ProductRatingSummaryDto> GetProductRatingSummaryAsync(Guid productId, CancellationToken cancellationToken);
}
