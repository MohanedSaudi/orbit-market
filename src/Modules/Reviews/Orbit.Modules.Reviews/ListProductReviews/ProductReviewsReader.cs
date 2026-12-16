using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.Modules.Reviews.ListProductReviews;

internal interface IProductReviewsReader
{
    Task<ListProductReviewsResponse> GetApprovedAsync(
        Guid productId,
        int page,
        int pageSize,
        CancellationToken cancellationToken);
}

internal sealed class DapperProductReviewsReader(IDbConnectionFactory connectionFactory) : IProductReviewsReader
{
    public async Task<ListProductReviewsResponse> GetApprovedAsync(
        Guid productId,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        int offset = (page - 1) * pageSize;

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        const string countSql = """
            SELECT COUNT(*)::int
            FROM reviews.reviews
            WHERE product_id = @ProductId
              AND status = @Status
              AND deleted_at_utc IS NULL;
            """;

        const string itemsSql = """
            SELECT id AS ReviewId,
                   product_id AS ProductId,
                   author_display_name AS AuthorDisplayName,
                   is_anonymized AS IsAnonymized,
                   rating AS Rating,
                   title AS Title,
                   body AS Body,
                   created_at_utc AS CreatedAtUtc
            FROM reviews.reviews
            WHERE product_id = @ProductId
              AND status = @Status
              AND deleted_at_utc IS NULL
            ORDER BY created_at_utc DESC, id DESC
            LIMIT @Limit OFFSET @Offset;
            """;

        string approvedStatus = nameof(ReviewStatus.Approved);
        int totalCount = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            countSql,
            new { ProductId = productId, Status = approvedStatus },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        if (totalCount == 0)
        {
            return new ListProductReviewsResponse(productId, page, pageSize, 0, []);
        }

        IEnumerable<ProductReviewRow> rows = await connection.QueryAsync<ProductReviewRow>(
            new CommandDefinition(
                itemsSql,
                new { ProductId = productId, Status = approvedStatus, Limit = pageSize, Offset = offset },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        ProductReviewItemResponse[] items =
        [
            .. rows.Select(row => new ProductReviewItemResponse(
                row.ReviewId,
                row.ProductId,
                row.AuthorDisplayName,
                row.IsAnonymized,
                row.Rating,
                row.Title,
                row.Body,
                row.CreatedAtUtc)),
        ];

        return new ListProductReviewsResponse(productId, page, pageSize, totalCount, items);
    }

    private sealed class ProductReviewRow
    {
        public Guid ReviewId { get; init; }
        public Guid ProductId { get; init; }
        public string AuthorDisplayName { get; init; } = string.Empty;
        public bool IsAnonymized { get; init; }
        public int Rating { get; init; }
        public string Title { get; init; } = string.Empty;
        public string Body { get; init; } = string.Empty;
        public DateTimeOffset CreatedAtUtc { get; init; }
    }
}
