using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.Modules.Reviews.ListPendingReviews;

internal interface IPendingReviewsReader
{
    Task<ListPendingReviewsResponse> GetPendingAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken);
}

internal sealed class DapperPendingReviewsReader(IDbConnectionFactory connectionFactory) : IPendingReviewsReader
{
    public async Task<ListPendingReviewsResponse> GetPendingAsync(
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
            WHERE status = @Status
              AND deleted_at_utc IS NULL;
            """;

        const string itemsSql = """
            SELECT id AS ReviewId,
                   product_id AS ProductId,
                   author_display_name AS AuthorDisplayName,
                   rating AS Rating,
                   title AS Title,
                   body AS Body,
                   created_at_utc AS CreatedAtUtc
            FROM reviews.reviews
            WHERE status = @Status
              AND deleted_at_utc IS NULL
            ORDER BY created_at_utc ASC, id ASC
            LIMIT @Limit OFFSET @Offset;
            """;

        string pendingStatus = nameof(ReviewStatus.Pending);
        int totalCount = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            countSql,
            new { Status = pendingStatus },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        if (totalCount == 0)
        {
            return new ListPendingReviewsResponse(page, pageSize, 0, []);
        }

        IEnumerable<PendingReviewRow> rows = await connection.QueryAsync<PendingReviewRow>(
            new CommandDefinition(
                itemsSql,
                new { Status = pendingStatus, Limit = pageSize, Offset = offset },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        PendingReviewItemResponse[] items =
        [
            .. rows.Select(row => new PendingReviewItemResponse(
                row.ReviewId,
                row.ProductId,
                row.AuthorDisplayName,
                row.Rating,
                row.Title,
                row.Body,
                row.CreatedAtUtc)),
        ];

        return new ListPendingReviewsResponse(page, pageSize, totalCount, items);
    }

    private sealed class PendingReviewRow
    {
        public Guid ReviewId { get; init; }
        public Guid ProductId { get; init; }
        public string AuthorDisplayName { get; init; } = string.Empty;
        public int Rating { get; init; }
        public string Title { get; init; } = string.Empty;
        public string Body { get; init; } = string.Empty;
        public DateTimeOffset CreatedAtUtc { get; init; }
    }
}
