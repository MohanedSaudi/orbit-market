using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Reviews.Contracts.Dtos;

namespace Orbit.Modules.Reviews.GetRatingSummary;

internal interface IRatingSummaryReader
{
    Task<ProductRatingSummaryDto> GetSummaryAsync(Guid productId, CancellationToken cancellationToken);
}

internal sealed class DapperRatingSummaryReader(IDbConnectionFactory connectionFactory) : IRatingSummaryReader
{
    public async Task<ProductRatingSummaryDto> GetSummaryAsync(Guid productId, CancellationToken cancellationToken)
    {
        if (productId == Guid.Empty)
        {
            return new ProductRatingSummaryDto(productId, 0m, 0, 0, 0, 0, 0, 0);
        }

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        const string sql = """
            SELECT COALESCE(ROUND(AVG(rating)::numeric, 2), 0)::numeric AS AverageRating,
                   COUNT(*)::int AS ReviewCount,
                   COUNT(*) FILTER (WHERE rating = 1)::int AS OneStarCount,
                   COUNT(*) FILTER (WHERE rating = 2)::int AS TwoStarCount,
                   COUNT(*) FILTER (WHERE rating = 3)::int AS ThreeStarCount,
                   COUNT(*) FILTER (WHERE rating = 4)::int AS FourStarCount,
                   COUNT(*) FILTER (WHERE rating = 5)::int AS FiveStarCount
            FROM reviews.reviews
            WHERE product_id = @ProductId
              AND status = @Status
              AND deleted_at_utc IS NULL;
            """;

        RatingSummaryRow? row = await connection.QuerySingleOrDefaultAsync<RatingSummaryRow>(
            new CommandDefinition(
                sql,
                new { ProductId = productId, Status = nameof(ReviewStatus.Approved) },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row is null
            ? new ProductRatingSummaryDto(productId, 0m, 0, 0, 0, 0, 0, 0)
            : new ProductRatingSummaryDto(
                productId,
                row.AverageRating,
                row.ReviewCount,
                row.OneStarCount,
                row.TwoStarCount,
                row.ThreeStarCount,
                row.FourStarCount,
                row.FiveStarCount);
    }

    private sealed class RatingSummaryRow
    {
        public decimal AverageRating { get; init; }
        public int ReviewCount { get; init; }
        public int OneStarCount { get; init; }
        public int TwoStarCount { get; init; }
        public int ThreeStarCount { get; init; }
        public int FourStarCount { get; init; }
        public int FiveStarCount { get; init; }
    }
}
