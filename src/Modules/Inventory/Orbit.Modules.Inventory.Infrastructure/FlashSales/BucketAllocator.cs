using System.Data;
using System.Data.Common;
using System.Diagnostics;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Domain.FlashSales;
using Orbit.Modules.Inventory.Domain.StockItems;
using Orbit.Modules.Inventory.Infrastructure.Persistence;

namespace Orbit.Modules.Inventory.Infrastructure.FlashSales;

internal sealed class ActiveFlashSaleRuleSqlRow
{
    public Guid RuleId { get; init; }

    public Guid StoreId { get; init; }

    public Guid StockItemId { get; init; }

    public Guid SkuId { get; init; }

    public int MaxPerBuyer { get; init; }

    public int BucketCount { get; init; }
}

internal sealed class ReservedBucketSqlRow
{
    public Guid BucketId { get; init; }

    public int BucketIndex { get; init; }

    public int Allocated { get; init; }

    public int Reserved { get; init; }

    public int Committed { get; init; }
}

internal interface IBucketAllocatorSqlSession
{
    bool HasActiveTransaction { get; }

    Task CreateSavepointAsync(string name, CancellationToken cancellationToken);

    Task RollbackToSavepointAsync(string name, CancellationToken cancellationToken);

    Task ReleaseSavepointAsync(string name, CancellationToken cancellationToken);

    Task<ActiveFlashSaleRuleSqlRow?> QueryActiveRuleAsync(
        string sql,
        Guid skuId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken);

    Task<int?> ExecuteBuyerLimitUpsertAsync(
        string sql,
        Guid flashSaleRuleId,
        Guid buyerId,
        int quantity,
        int maxPerBuyer,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken);

    Task<ReservedBucketSqlRow?> ExecuteReserveBucketAsync(
        string sql,
        Guid flashSaleRuleId,
        int startBucket,
        int bucketCount,
        int quantity,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken);

    Task<int> QueryTotalAvailableAsync(
        string sql,
        Guid flashSaleRuleId,
        CancellationToken cancellationToken);

    Task<int> ExecuteCommitBucketAsync(
        string sql,
        Guid bucketId,
        int quantity,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken);

    Task<int> ExecuteReleaseBucketAsync(
        string sql,
        Guid bucketId,
        int quantity,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken);

    Task<int> ExecuteReleaseBuyerUsageAsync(
        string sql,
        Guid flashSaleRuleId,
        Guid buyerId,
        int quantity,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken);
}

internal sealed class EfCoreBucketAllocatorSqlSession(
    InventoryDbContext dbContext) : IBucketAllocatorSqlSession
{
    public bool HasActiveTransaction => dbContext.Database.CurrentTransaction is not null;

    public Task CreateSavepointAsync(string name, CancellationToken cancellationToken) =>
        GetRequiredTransaction().CreateSavepointAsync(name, cancellationToken);

    public Task RollbackToSavepointAsync(string name, CancellationToken cancellationToken) =>
        GetRequiredTransaction().RollbackToSavepointAsync(name, cancellationToken);

    public Task ReleaseSavepointAsync(string name, CancellationToken cancellationToken) =>
        GetRequiredTransaction().ReleaseSavepointAsync(name, cancellationToken);

    public async Task<ActiveFlashSaleRuleSqlRow?> QueryActiveRuleAsync(
        string sql,
        Guid skuId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        (DbConnection connection, DbTransaction? transaction) = await GetConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.QuerySingleOrDefaultAsync<ActiveFlashSaleRuleSqlRow>(
            new CommandDefinition(
                commandText: sql,
                parameters: new { SkuId = skuId, UtcNow = utcNow.ToUniversalTime() },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<int?> ExecuteBuyerLimitUpsertAsync(
        string sql,
        Guid flashSaleRuleId,
        Guid buyerId,
        int quantity,
        int maxPerBuyer,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        (DbConnection connection, DbTransaction? transaction) = await GetConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.QuerySingleOrDefaultAsync<int?>(
            new CommandDefinition(
                commandText: sql,
                parameters: new
                {
                    FlashSaleRuleId = flashSaleRuleId,
                    BuyerId = buyerId,
                    Quantity = quantity,
                    MaxPerBuyer = maxPerBuyer,
                    UpdatedAt = updatedAt.ToUniversalTime(),
                },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<ReservedBucketSqlRow?> ExecuteReserveBucketAsync(
        string sql,
        Guid flashSaleRuleId,
        int startBucket,
        int bucketCount,
        int quantity,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        (DbConnection connection, DbTransaction? transaction) = await GetConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.QuerySingleOrDefaultAsync<ReservedBucketSqlRow>(
            new CommandDefinition(
                commandText: sql,
                parameters: new
                {
                    FlashSaleRuleId = flashSaleRuleId,
                    StartBucket = startBucket,
                    BucketCount = bucketCount,
                    Quantity = quantity,
                    UpdatedAt = updatedAt.ToUniversalTime(),
                },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<int> QueryTotalAvailableAsync(
        string sql,
        Guid flashSaleRuleId,
        CancellationToken cancellationToken)
    {
        (DbConnection connection, DbTransaction? transaction) = await GetConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.QuerySingleAsync<int>(
            new CommandDefinition(
                commandText: sql,
                parameters: new { FlashSaleRuleId = flashSaleRuleId },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<int> ExecuteCommitBucketAsync(
        string sql,
        Guid bucketId,
        int quantity,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        (DbConnection connection, DbTransaction? transaction) = await GetConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.ExecuteAsync(
            new CommandDefinition(
                commandText: sql,
                parameters: new
                {
                    BucketId = bucketId,
                    Quantity = quantity,
                    UpdatedAt = updatedAt.ToUniversalTime(),
                },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<int> ExecuteReleaseBucketAsync(
        string sql,
        Guid bucketId,
        int quantity,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        (DbConnection connection, DbTransaction? transaction) = await GetConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.ExecuteAsync(
            new CommandDefinition(
                commandText: sql,
                parameters: new
                {
                    BucketId = bucketId,
                    Quantity = quantity,
                    UpdatedAt = updatedAt.ToUniversalTime(),
                },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<int> ExecuteReleaseBuyerUsageAsync(
        string sql,
        Guid flashSaleRuleId,
        Guid buyerId,
        int quantity,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        (DbConnection connection, DbTransaction? transaction) = await GetConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.ExecuteAsync(
            new CommandDefinition(
                commandText: sql,
                parameters: new
                {
                    FlashSaleRuleId = flashSaleRuleId,
                    BuyerId = buyerId,
                    Quantity = quantity,
                    UpdatedAt = updatedAt.ToUniversalTime(),
                },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private IDbContextTransaction GetRequiredTransaction() =>
        dbContext.Database.CurrentTransaction
        ?? throw new InvalidOperationException("An active database transaction is required for savepoint operations.");

    private async Task<(DbConnection Connection, DbTransaction? Transaction)> GetConnectionAsync(
        CancellationToken cancellationToken)
    {
        DbConnection connection = dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await dbContext.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        return (connection, dbContext.Database.CurrentTransaction?.GetDbTransaction());
    }
}

/// <summary>
/// Allocates flash-sale stock across sharded <c>flash_sale_buckets</c> rows using <c>FOR UPDATE SKIP LOCKED</c>
/// and enforces per-buyer <see cref="PurchaseLimit"/> atomically via <c>flash_sale_buyer_usages</c>.
/// </summary>
internal sealed class BucketAllocator(
    IBucketAllocatorSqlSession sqlSession,
    ILogger<BucketAllocator> logger) : IBucketAllocator
{
    private const string SkipLockedSavepointName = "orbit_flash_sale_skip_locked";

    internal const string FindActiveRuleSql = """
        SELECT r.id AS RuleId,
               r.store_id AS StoreId,
               r.stock_item_id AS StockItemId,
               r.sku_id AS SkuId,
               r.max_per_buyer AS MaxPerBuyer,
               r.bucket_count AS BucketCount
        FROM inventory.flash_sale_rules r
        WHERE r.sku_id = @SkuId
          AND r.is_active = TRUE
          AND r.starts_at <= @UtcNow
          AND r.ends_at > @UtcNow
        ORDER BY r.created_at DESC, r.id DESC
        LIMIT 1;
        """;

    internal const string TryIncrementBuyerUsageSql = """
        INSERT INTO inventory.flash_sale_buyer_usages (flash_sale_rule_id, buyer_id, reserved_quantity, updated_at)
        SELECT @FlashSaleRuleId, @BuyerId, @Quantity, @UpdatedAt
        WHERE @Quantity <= @MaxPerBuyer
        ON CONFLICT (flash_sale_rule_id, buyer_id)
        DO UPDATE SET
            reserved_quantity = inventory.flash_sale_buyer_usages.reserved_quantity + EXCLUDED.reserved_quantity,
            updated_at = EXCLUDED.updated_at
        WHERE inventory.flash_sale_buyer_usages.reserved_quantity + EXCLUDED.reserved_quantity <= @MaxPerBuyer
        RETURNING reserved_quantity;
        """;

    internal const string ReserveBucketSkipLockedSql = """
        UPDATE inventory.flash_sale_buckets
        SET reserved = reserved + @Quantity,
            updated_at = @UpdatedAt
        WHERE id = (
            SELECT id
            FROM inventory.flash_sale_buckets
            WHERE flash_sale_rule_id = @FlashSaleRuleId
              AND (allocated - reserved - committed) >= @Quantity
            ORDER BY ((bucket_index - @StartBucket + @BucketCount) % @BucketCount) ASC
            LIMIT 1
            FOR UPDATE SKIP LOCKED
        )
          AND (allocated - reserved - committed) >= @Quantity
        RETURNING id AS BucketId,
                  bucket_index AS BucketIndex,
                  allocated AS Allocated,
                  reserved AS Reserved,
                  committed AS Committed;
        """;

    internal const string ReserveBucketFallbackSql = """
        UPDATE inventory.flash_sale_buckets
        SET reserved = reserved + @Quantity,
            updated_at = @UpdatedAt
        WHERE id = (
            SELECT id
            FROM inventory.flash_sale_buckets
            WHERE flash_sale_rule_id = @FlashSaleRuleId
              AND (allocated - reserved - committed) >= @Quantity
            ORDER BY bucket_index ASC
            LIMIT 1
            FOR UPDATE
        )
          AND (allocated - reserved - committed) >= @Quantity
        RETURNING id AS BucketId,
                  bucket_index AS BucketIndex,
                  allocated AS Allocated,
                  reserved AS Reserved,
                  committed AS Committed;
        """;

    internal const string QueryTotalAvailableSql = """
        SELECT COALESCE(SUM(allocated - reserved - committed), 0)::integer
        FROM inventory.flash_sale_buckets
        WHERE flash_sale_rule_id = @FlashSaleRuleId;
        """;

    internal const string CommitBucketSql = """
        UPDATE inventory.flash_sale_buckets
        SET reserved = reserved - @Quantity,
            committed = committed + @Quantity,
            updated_at = @UpdatedAt
        WHERE id = @BucketId
          AND reserved >= @Quantity;
        """;

    internal const string ReleaseBucketSql = """
        UPDATE inventory.flash_sale_buckets
        SET reserved = reserved - @Quantity,
            updated_at = @UpdatedAt
        WHERE id = @BucketId
          AND reserved >= @Quantity;
        """;

    internal const string ReleaseBuyerUsageSql = """
        UPDATE inventory.flash_sale_buyer_usages
        SET reserved_quantity = GREATEST(0, reserved_quantity - @Quantity),
            updated_at = @UpdatedAt
        WHERE flash_sale_rule_id = @FlashSaleRuleId
          AND buyer_id = @BuyerId;
        """;

    public async Task<ActiveFlashSaleRuleSnapshot?> FindActiveRuleAsync(
        SkuId skuId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(skuId);

        ActiveFlashSaleRuleSqlRow? row = await sqlSession
            .QueryActiveRuleAsync(FindActiveRuleSql, skuId.Value, utcNow, cancellationToken)
            .ConfigureAwait(false);

        return row is null
            ? null
            : new ActiveFlashSaleRuleSnapshot(
                FlashSaleRuleId.From(row.RuleId),
                row.StoreId,
                StockItemId.From(row.StockItemId),
                SkuId.From(row.SkuId),
                row.MaxPerBuyer,
                row.BucketCount);
    }

    public async Task<BucketReserveResult> TryReserveAsync(
        ActiveFlashSaleRuleSnapshot rule,
        Guid buyerId,
        Quantity quantity,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(quantity);

        using Activity? activity = InventoryTelemetry.ActivitySource.StartActivity("inventory.flash_sale.reserve_bucket");
        activity?.SetTag("orbit.inventory.flash_sale_rule_id", rule.RuleId.Value);
        activity?.SetTag("orbit.inventory.sku_id", rule.SkuId.Value);
        activity?.SetTag("orbit.inventory.bucket_count", rule.BucketCount);

        if (quantity.IsZero)
        {
            return BucketReserveResult.Failure(StockErrors.InvalidQuantity, availableQuantity: 0);
        }

        if (buyerId == Guid.Empty)
        {
            return BucketReserveResult.Failure(Domain.Reservations.ReservationErrors.InvalidBuyerId, availableQuantity: 0);
        }

        if (quantity.Value > rule.MaxPerBuyer)
        {
            RecordLimitRejection(rule, buyerId, quantity.Value, activity);
            return BucketReserveResult.Failure(FlashSaleErrors.PurchaseLimitExceeded, availableQuantity: 0);
        }

        int? nextBuyerUsage = await sqlSession
            .ExecuteBuyerLimitUpsertAsync(
                TryIncrementBuyerUsageSql,
                rule.RuleId.Value,
                buyerId,
                quantity.Value,
                rule.MaxPerBuyer,
                utcNow,
                cancellationToken)
            .ConfigureAwait(false);

        if (nextBuyerUsage is null)
        {
            RecordLimitRejection(rule, buyerId, quantity.Value, activity);
            return BucketReserveResult.Failure(FlashSaleErrors.PurchaseLimitExceeded, availableQuantity: 0);
        }

        int startBucket = ComputeStartBucket(buyerId, rule.BucketCount);
        activity?.SetTag("orbit.inventory.start_bucket", startBucket);

        bool useSavepoint = sqlSession.HasActiveTransaction;
        if (useSavepoint)
        {
            await sqlSession.CreateSavepointAsync(SkipLockedSavepointName, cancellationToken).ConfigureAwait(false);
        }

        ReservedBucketSqlRow? reserved = await sqlSession
            .ExecuteReserveBucketAsync(
                ReserveBucketSkipLockedSql,
                rule.RuleId.Value,
                startBucket,
                rule.BucketCount,
                quantity.Value,
                utcNow,
                cancellationToken)
            .ConfigureAwait(false);

        // If all remaining buckets with stock were transiently locked during SKIP LOCKED,
        // roll back the savepoint first to release any EvalPlanQual row locks acquired in
        // rotated bucket order, then perform one deterministic bucket_index ASC fallback probe.
        if (reserved is null)
        {
            if (useSavepoint)
            {
                await sqlSession.RollbackToSavepointAsync(SkipLockedSavepointName, cancellationToken).ConfigureAwait(false);
                await sqlSession.ReleaseSavepointAsync(SkipLockedSavepointName, cancellationToken).ConfigureAwait(false);
            }

            reserved = await sqlSession
                .ExecuteReserveBucketAsync(
                    ReserveBucketFallbackSql,
                    rule.RuleId.Value,
                    startBucket,
                    rule.BucketCount,
                    quantity.Value,
                    utcNow,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        else if (useSavepoint)
        {
            await sqlSession.ReleaseSavepointAsync(SkipLockedSavepointName, cancellationToken).ConfigureAwait(false);
        }

        if (reserved is null)
        {
            await sqlSession
                .ExecuteReleaseBuyerUsageAsync(
                    ReleaseBuyerUsageSql,
                    rule.RuleId.Value,
                    buyerId,
                    quantity.Value,
                    utcNow,
                    cancellationToken)
                .ConfigureAwait(false);

            int totalAvailable = await sqlSession
                .QueryTotalAvailableAsync(QueryTotalAvailableSql, rule.RuleId.Value, cancellationToken)
                .ConfigureAwait(false);

            activity?.SetTag("orbit.inventory.failure_code", StockErrors.InsufficientStock.Code);
            return BucketReserveResult.Failure(StockErrors.InsufficientStock, totalAvailable);
        }

        activity?.SetTag("orbit.inventory.bucket_index", reserved.BucketIndex);
        InventoryTelemetry.FlashSaleBucketReservations.Add(
            1,
            new KeyValuePair<string, object?>("bucket_index", reserved.BucketIndex));

        return BucketReserveResult.Success(
            FlashSaleBucketId.From(reserved.BucketId),
            reserved.BucketIndex,
            reserved.Allocated,
            reserved.Reserved,
            reserved.Committed);
    }

    public async Task<Result> TryCommitAsync(
        FlashSaleBucketId bucketId,
        Quantity quantity,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bucketId);
        ArgumentNullException.ThrowIfNull(quantity);

        int affected = await sqlSession
            .ExecuteCommitBucketAsync(CommitBucketSql, bucketId.Value, quantity.Value, utcNow, cancellationToken)
            .ConfigureAwait(false);

        return affected == 1 ? Result.Success() : StockErrors.InsufficientReservedStock;
    }

    public async Task<Result> TryReleaseAsync(
        FlashSaleRuleId ruleId,
        FlashSaleBucketId bucketId,
        Guid buyerId,
        Quantity quantity,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ruleId);
        ArgumentNullException.ThrowIfNull(bucketId);
        ArgumentNullException.ThrowIfNull(quantity);

        int affected = await sqlSession
            .ExecuteReleaseBucketAsync(ReleaseBucketSql, bucketId.Value, quantity.Value, utcNow, cancellationToken)
            .ConfigureAwait(false);

        if (affected != 1)
        {
            return StockErrors.InsufficientReservedStock;
        }

        if (buyerId != Guid.Empty)
        {
            await sqlSession
                .ExecuteReleaseBuyerUsageAsync(
                    ReleaseBuyerUsageSql,
                    ruleId.Value,
                    buyerId,
                    quantity.Value,
                    utcNow,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        return Result.Success();
    }

    internal static int ComputeStartBucket(Guid buyerId, int bucketCount)
    {
        if (bucketCount <= 1)
        {
            return 0;
        }

        Span<byte> bytes = stackalloc byte[16];
        buyerId.TryWriteBytes(bytes);

        // 32-bit FNV-1a over all 16 GUID bytes uniformly disperses GUIDv7 buyers created in the same millisecond.
        uint hash = 2166136261u;
        for (int i = 0; i < bytes.Length; i++)
        {
            hash ^= bytes[i];
            hash *= 16777619u;
        }

        return (int)(hash % (uint)bucketCount);
    }

    private void RecordLimitRejection(
        ActiveFlashSaleRuleSnapshot rule,
        Guid buyerId,
        int requested,
        Activity? activity)
    {
        activity?.SetTag("orbit.inventory.failure_code", FlashSaleErrors.PurchaseLimitExceeded.Code);
        InventoryTelemetry.FlashSalePurchaseLimitRejections.Add(1);
        InventoryTelemetry.FlashSalePurchaseLimitRejected(
            logger,
            rule.RuleId.Value,
            rule.SkuId.Value,
            buyerId,
            requested,
            rule.MaxPerBuyer);
    }
}
