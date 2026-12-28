using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Application.IntegrationEventHandlers;

namespace Orbit.Modules.Catalog.Infrastructure.Products;

internal sealed class DapperListingReadCopyRepository(
    IDbConnectionFactory connectionFactory,
    IConsumerTransactionAccessor? transactionAccessor = null) : IListingReadCopyRepository
{
    private const string SelectSkuSql = """
        SELECT p.id AS ProductId,
               p.store_id AS StoreId,
               p.category_id AS CategoryId,
               v.price_aggregate_version AS PriceAggregateVersion,
               v.stock_aggregate_version AS StockAggregateVersion
        FROM "catalog".variants v
        INNER JOIN "catalog".products p ON p.id = v.product_id
        WHERE v.id = @SkuId
          AND p.store_id = @StoreId
        LIMIT 1;
        """;

    private const string UpdateVariantPriceSql = """
        UPDATE "catalog".variants
        SET display_price_minor = @PriceMinor,
            currency = @Currency,
            price_aggregate_version = @AggregateVersion
        WHERE id = @SkuId;
        """;

    private const string RefreshProductMinPriceSql = """
        UPDATE "catalog".products p
        SET min_price_minor = (
                SELECT MIN(v.display_price_minor)
                FROM "catalog".variants v
                WHERE v.product_id = @ProductId
                  AND v.is_active = TRUE
                  AND v.display_price_minor IS NOT NULL
            ),
            currency = @Currency
        WHERE p.id = @ProductId;
        """;

    private const string UpdateVariantStockSql = """
        UPDATE "catalog".variants
        SET available_quantity = @AvailableAfter,
            stock_aggregate_version = @AggregateVersion
        WHERE id = @SkuId;
        """;

    private const string UpdateProductRatingSql = """
        UPDATE "catalog".products
        SET rating_average = ROUND(((rating_average * rating_count) + @Rating)::numeric / (rating_count + 1), 2),
            rating_count = rating_count + 1
        WHERE id = @ProductId
          AND store_id = @StoreId
        RETURNING id AS ProductId,
                  store_id AS StoreId,
                  category_id AS CategoryId,
                  rating_count AS StockAggregateVersion;
        """;

    public async Task<ListingReadCopyUpdateResult> ApplyPriceChangeAsync(
        Guid skuId,
        Guid storeId,
        long newUnitPriceMinorUnits,
        string currencyCode,
        long aggregateVersion,
        CancellationToken cancellationToken)
    {
        SkuContextRow? row = await QuerySingleOrDefaultAsync<SkuContextRow>(
            SelectSkuSql,
            new { SkuId = skuId, StoreId = storeId },
            cancellationToken).ConfigureAwait(false);

        if (row is null)
        {
            return new ListingReadCopyUpdateResult(
                ListingReadCopyUpdateStatus.NotFound,
                null,
                null,
                null,
                0);
        }

        if (aggregateVersion > 0 && row.PriceAggregateVersion > 0 && aggregateVersion < row.PriceAggregateVersion)
        {
            return new ListingReadCopyUpdateResult(
                ListingReadCopyUpdateStatus.IgnoredStale,
                row.ProductId,
                row.StoreId,
                row.CategoryId,
                row.PriceAggregateVersion);
        }

        long persistedVersion = Math.Max(aggregateVersion, row.PriceAggregateVersion);
        await ExecuteAsync(
            UpdateVariantPriceSql,
            new
            {
                SkuId = skuId,
                PriceMinor = newUnitPriceMinorUnits,
                Currency = currencyCode,
                AggregateVersion = persistedVersion
            },
            cancellationToken).ConfigureAwait(false);

        await ExecuteAsync(
            RefreshProductMinPriceSql,
            new
            {
                row.ProductId,
                Currency = currencyCode
            },
            cancellationToken).ConfigureAwait(false);

        return new ListingReadCopyUpdateResult(
            ListingReadCopyUpdateStatus.Updated,
            row.ProductId,
            row.StoreId,
            row.CategoryId,
            persistedVersion);
    }

    public async Task<ListingReadCopyUpdateResult> ApplyStockAvailabilityAsync(
        Guid skuId,
        Guid storeId,
        int availableAfter,
        long aggregateVersion,
        CancellationToken cancellationToken)
    {
        SkuContextRow? row = await QuerySingleOrDefaultAsync<SkuContextRow>(
            SelectSkuSql,
            new { SkuId = skuId, StoreId = storeId },
            cancellationToken).ConfigureAwait(false);

        if (row is null)
        {
            return new ListingReadCopyUpdateResult(
                ListingReadCopyUpdateStatus.NotFound,
                null,
                null,
                null,
                0);
        }

        if (aggregateVersion > 0 && row.StockAggregateVersion > 0 && aggregateVersion < row.StockAggregateVersion)
        {
            return new ListingReadCopyUpdateResult(
                ListingReadCopyUpdateStatus.IgnoredStale,
                row.ProductId,
                row.StoreId,
                row.CategoryId,
                row.StockAggregateVersion);
        }

        long persistedVersion = Math.Max(aggregateVersion, row.StockAggregateVersion);
        await ExecuteAsync(
            UpdateVariantStockSql,
            new
            {
                SkuId = skuId,
                AvailableAfter = Math.Max(0, availableAfter),
                AggregateVersion = persistedVersion
            },
            cancellationToken).ConfigureAwait(false);

        return new ListingReadCopyUpdateResult(
            ListingReadCopyUpdateStatus.Updated,
            row.ProductId,
            row.StoreId,
            row.CategoryId,
            persistedVersion);
    }

    public async Task<ListingReadCopyUpdateResult> ApplyReviewPublishedAsync(
        Guid productId,
        Guid storeId,
        Guid reviewId,
        int rating,
        CancellationToken cancellationToken)
    {
        _ = reviewId;
        SkuContextRow? row = await QuerySingleOrDefaultAsync<SkuContextRow>(
            UpdateProductRatingSql,
            new { ProductId = productId, StoreId = storeId, Rating = rating },
            cancellationToken).ConfigureAwait(false);

        return row is null
            ? new ListingReadCopyUpdateResult(ListingReadCopyUpdateStatus.NotFound, null, null, null, 0)
            : new ListingReadCopyUpdateResult(ListingReadCopyUpdateStatus.Updated, row.ProductId, row.StoreId, row.CategoryId, row.StockAggregateVersion);
    }

    private async Task<T?> QuerySingleOrDefaultAsync<T>(
        string sql,
        object parameters,
        CancellationToken cancellationToken)
    {
        if (transactionAccessor?.HasActiveTransaction == true)
        {
            return await transactionAccessor
                .QuerySingleOrDefaultAsync<T>(sql, parameters, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        await using DbConnection connection = await connectionFactory
            .OpenWriteConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.QuerySingleOrDefaultAsync<T>(
            new CommandDefinition(sql, parameters, cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private async Task<int> ExecuteAsync(
        string sql,
        object parameters,
        CancellationToken cancellationToken)
    {
        if (transactionAccessor?.HasActiveTransaction == true)
        {
            return await transactionAccessor
                .ExecuteAsync(sql, parameters, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        await using DbConnection connection = await connectionFactory
            .OpenWriteConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.ExecuteAsync(
            new CommandDefinition(sql, parameters, cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private sealed class SkuContextRow
    {
        public Guid ProductId { get; init; }
        public Guid StoreId { get; init; }
        public Guid CategoryId { get; init; }
        public long PriceAggregateVersion { get; init; }
        public long StockAggregateVersion { get; init; }
    }
}
