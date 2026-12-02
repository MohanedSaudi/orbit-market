using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Application.Products.SearchListings;
using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Infrastructure.Persistence;

internal sealed class DapperListingSearchReadRepository(
    IDbConnectionFactory connectionFactory) : IListingSearchReadRepository
{
    private const string BaseCteSql = """
        WITH RECURSIVE category_tree AS (
            SELECT c.id
            FROM "catalog".categories c
            WHERE @CategoryId IS NOT NULL AND c.id = @CategoryId
            UNION ALL
            SELECT child.id
            FROM "catalog".categories child
            INNER JOIN category_tree ct ON child.parent_id = ct.id
        ),
        filtered AS (
            SELECT
                p.id AS ProductId,
                p.store_id AS StoreId,
                s.name AS StoreName,
                s.name_ar AS StoreNameAr,
                p.category_id AS CategoryId,
                p.title_ar AS TitleAr,
                p.title_en AS TitleEn,
                p.slug AS Slug,
                p.brand AS Brand,
                p.min_price_minor AS MinPriceMinor,
                p.currency AS Currency,
                p.rating_average AS RatingAverage,
                p.rating_count AS RatingCount,
                (
                    SELECT pm.storage_key
                    FROM "catalog".product_media pm
                    WHERE pm.product_id = p.id
                    ORDER BY pm.is_primary DESC, pm.display_order ASC, pm.id ASC
                    LIMIT 1
                ) AS PrimaryImageStorageKey,
                p.published_at AS PublishedAt,
                COALESCE(p.published_at, '1970-01-01 00:00:00+00'::timestamptz) AS SortPublishedAt,
                CASE
                    WHEN @HasQuery THEN
                        CAST(
                            ROUND((
                                ts_rank_cd(
                                    p.search_vector,
                                    plainto_tsquery('simple', @NormalizedQuery) || plainto_tsquery('english', @RawQuery)
                                ) * 1000.0
                                + GREATEST(
                                    "catalog".similarity(p.search_text_ar, @NormalizedQuery),
                                    "catalog".similarity(p.search_text_en, @LowerQuery)
                                ) * 1000.0
                            )::numeric, 0)
                            AS bigint
                        )
                    ELSE 0::bigint
                END AS RelevanceScore,
                COALESCE(p.min_price_minor, @NullPriceSentinel) AS PriceSortValue
            FROM "catalog".products p
            LEFT JOIN "catalog".store_summaries s ON s.id = p.store_id
            WHERE p.status = 'Published'
              AND COALESCE(s.is_active, TRUE) = TRUE
              AND (@CategoryId IS NULL OR p.category_id IN (SELECT id FROM category_tree))
              AND (@NormalizedBrand IS NULL OR p.brand_normalized = @NormalizedBrand)
              AND (@MinPriceMinor IS NULL OR p.min_price_minor >= @MinPriceMinor)
              AND (@MaxPriceMinor IS NULL OR p.min_price_minor <= @MaxPriceMinor)
              AND (@MinRating IS NULL OR p.rating_average >= @MinRating)
              AND (
                  NOT @HasQuery
                  OR p.search_vector @@ plainto_tsquery('simple', @NormalizedQuery)
                  OR p.search_vector @@ plainto_tsquery('english', @RawQuery)
                  OR p.search_text_ar OPERATOR("catalog".%) @NormalizedQuery
                  OR p.search_text_ar LIKE @NormalizedLikePattern ESCAPE '\'
                  OR p.search_text_en OPERATOR("catalog".%) @LowerQuery
                  OR p.search_text_en LIKE @LowerLikePattern ESCAPE '\'
              )
        )
        SELECT
            ProductId,
            StoreId,
            StoreName,
            StoreNameAr,
            CategoryId,
            TitleAr,
            TitleEn,
            Slug,
            Brand,
            MinPriceMinor,
            Currency,
            RatingAverage,
            RatingCount,
            PrimaryImageStorageKey,
            PublishedAt,
            RelevanceScore,
            PriceSortValue
        FROM filtered
        """;

    private const string RelevanceSql = BaseCteSql + "\n" + """
        WHERE (NOT @HasCursor OR (RelevanceScore, ProductId) < (@CursorInt, @CursorId))
        ORDER BY RelevanceScore DESC, ProductId DESC
        LIMIT @Limit;
        """;

    private const string NewestSql = BaseCteSql + "\n" + """
        WHERE (NOT @HasCursor OR (SortPublishedAt, ProductId) < (@CursorTimestamp, @CursorId))
        ORDER BY SortPublishedAt DESC, ProductId DESC
        LIMIT @Limit;
        """;

    private const string PriceAscSql = BaseCteSql + "\n" + """
        WHERE (NOT @HasCursor OR (PriceSortValue, ProductId) > (@CursorInt, @CursorId))
        ORDER BY PriceSortValue ASC, ProductId ASC
        LIMIT @Limit;
        """;

    private const string PriceDescSql = BaseCteSql + "\n" + """
        WHERE (NOT @HasCursor OR (PriceSortValue, ProductId) < (@CursorInt, @CursorId))
        ORDER BY PriceSortValue DESC, ProductId DESC
        LIMIT @Limit;
        """;

    private const string RatingDescSql = BaseCteSql + "\n" + """
        WHERE (NOT @HasCursor OR (RatingAverage, ProductId) < (@CursorDecimal, @CursorId))
        ORDER BY RatingAverage DESC, ProductId DESC
        LIMIT @Limit;
        """;

    public async Task<IReadOnlyList<ListingSearchRow>> SearchAsync(
        ListingSearchCriteria criteria,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        string sql = criteria.SortBy switch
        {
            ListingSortBy.Relevance => RelevanceSql,
            ListingSortBy.Newest => NewestSql,
            ListingSortBy.PriceAsc => PriceAscSql,
            ListingSortBy.PriceDesc => PriceDescSql,
            ListingSortBy.RatingDesc => RatingDescSql,
            _ => NewestSql
        };

        bool hasQuery = !string.IsNullOrEmpty(criteria.NormalizedQuery);
        long nullPriceSentinel = criteria.SortBy == ListingSortBy.PriceAsc ? long.MaxValue : -1L;

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        IEnumerable<SearchRow> rows = await connection.QueryAsync<SearchRow>(
            new CommandDefinition(
                commandText: sql,
                parameters: new
                {
                    HasQuery = hasQuery,
                    RawQuery = criteria.RawQuery ?? string.Empty,
                    NormalizedQuery = criteria.NormalizedQuery ?? string.Empty,
                    LowerQuery = criteria.LowerQuery ?? string.Empty,
                    NormalizedLikePattern = criteria.NormalizedLikePattern ?? string.Empty,
                    LowerLikePattern = criteria.LowerLikePattern ?? string.Empty,
                    criteria.CategoryId,
                    criteria.NormalizedBrand,
                    criteria.MinPriceMinor,
                    criteria.MaxPriceMinor,
                    criteria.MinRating,
                    NullPriceSentinel = nullPriceSentinel,
                    HasCursor = criteria.Cursor is not null,
                    CursorInt = criteria.Cursor?.IntSortValue ?? 0L,
                    CursorDecimal = criteria.Cursor?.DecimalSortValue ?? 0m,
                    CursorTimestamp = (criteria.Cursor?.TimestampSortValue ?? DateTimeOffset.UnixEpoch).ToUniversalTime(),
                    CursorId = criteria.Cursor?.Id ?? Guid.Empty,
                    Limit = Math.Clamp(criteria.Limit, 1, 101)
                },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return
        [
            .. rows.Select(static r => new ListingSearchRow(
                new ListingSummaryDto(
                    r.ProductId,
                    r.StoreId,
                    r.StoreName,
                    r.StoreNameAr,
                    r.CategoryId,
                    new LocalizedTextDto(r.TitleAr, r.TitleEn),
                    r.Slug,
                    r.Brand,
                    r.MinPriceMinor,
                    r.Currency,
                    r.RatingAverage,
                    r.RatingCount,
                    r.PrimaryImageStorageKey,
                    r.PublishedAt),
                r.RelevanceScore,
                r.PriceSortValue)),
        ];
    }

    private sealed class SearchRow
    {
        public Guid ProductId { get; init; }

        public Guid StoreId { get; init; }

        public string? StoreName { get; init; }

        public string? StoreNameAr { get; init; }

        public Guid CategoryId { get; init; }

        public string TitleAr { get; init; } = string.Empty;

        public string TitleEn { get; init; } = string.Empty;

        public string Slug { get; init; } = string.Empty;

        public string? Brand { get; init; }

        public long? MinPriceMinor { get; init; }

        public string Currency { get; init; } = "EGP";

        public decimal RatingAverage { get; init; }

        public int RatingCount { get; init; }

        public string? PrimaryImageStorageKey { get; init; }

        public DateTimeOffset? PublishedAt { get; init; }

        public long RelevanceScore { get; init; }

        public long PriceSortValue { get; init; }
    }
}
