using System.Data;
using System.Data.Common;
using System.Diagnostics;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Domain.Reservations;
using Orbit.Modules.Inventory.Domain.StockItems;
using Orbit.Modules.Inventory.Infrastructure.Persistence;

namespace Orbit.Modules.Inventory.Infrastructure.StockItems;

internal sealed class AtomicReserveSqlRow
{
    public Guid StockItemId { get; init; }

    public Guid StoreId { get; init; }

    public Guid SkuId { get; init; }

    public int OnHand { get; init; }

    public int Reserved { get; init; }

    public int LowStockThreshold { get; init; }
}

internal sealed class StockDiagnosticSqlRow
{
    public bool IsActive { get; init; }

    public int Available { get; init; }
}

internal interface IAtomicStockSqlSession
{
    bool HasActiveTransaction { get; }

    Task CreateSavepointAsync(string name, CancellationToken cancellationToken);

    Task RollbackToSavepointAsync(string name, CancellationToken cancellationToken);

    Task ReleaseSavepointAsync(string name, CancellationToken cancellationToken);

    Task<AtomicReserveSqlRow?> ExecuteConditionalReserveAsync(
        string sql,
        Guid skuId,
        int quantity,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken);

    Task<StockDiagnosticSqlRow?> QueryStockDiagnosticAsync(
        string sql,
        Guid skuId,
        CancellationToken cancellationToken);

    Task<int> ExecuteConditionalCommitAsync(
        string sql,
        Guid stockItemId,
        int quantity,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken);

    Task<int> ExecuteConditionalReleaseAsync(
        string sql,
        Guid stockItemId,
        int quantity,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken);
}

internal sealed class EfCoreAtomicStockSqlSession(
    InventoryDbContext dbContext) : IAtomicStockSqlSession
{
    public bool HasActiveTransaction => dbContext.Database.CurrentTransaction is not null;

    public Task CreateSavepointAsync(string name, CancellationToken cancellationToken) =>
        GetRequiredTransaction().CreateSavepointAsync(name, cancellationToken);

    public Task RollbackToSavepointAsync(string name, CancellationToken cancellationToken) =>
        GetRequiredTransaction().RollbackToSavepointAsync(name, cancellationToken);

    public Task ReleaseSavepointAsync(string name, CancellationToken cancellationToken) =>
        GetRequiredTransaction().ReleaseSavepointAsync(name, cancellationToken);

    public async Task<AtomicReserveSqlRow?> ExecuteConditionalReserveAsync(
        string sql,
        Guid skuId,
        int quantity,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        (DbConnection connection, DbTransaction? transaction) = await GetConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.QuerySingleOrDefaultAsync<AtomicReserveSqlRow>(
            new CommandDefinition(
                commandText: sql,
                parameters: new { SkuId = skuId, Quantity = quantity, UpdatedAt = updatedAt.ToUniversalTime() },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<StockDiagnosticSqlRow?> QueryStockDiagnosticAsync(
        string sql,
        Guid skuId,
        CancellationToken cancellationToken)
    {
        (DbConnection connection, DbTransaction? transaction) = await GetConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.QuerySingleOrDefaultAsync<StockDiagnosticSqlRow>(
            new CommandDefinition(
                commandText: sql,
                parameters: new { SkuId = skuId },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<int> ExecuteConditionalCommitAsync(
        string sql,
        Guid stockItemId,
        int quantity,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        (DbConnection connection, DbTransaction? transaction) = await GetConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.ExecuteAsync(
            new CommandDefinition(
                commandText: sql,
                parameters: new { StockItemId = stockItemId, Quantity = quantity, UpdatedAt = updatedAt.ToUniversalTime() },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<int> ExecuteConditionalReleaseAsync(
        string sql,
        Guid stockItemId,
        int quantity,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        (DbConnection connection, DbTransaction? transaction) = await GetConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.ExecuteAsync(
            new CommandDefinition(
                commandText: sql,
                parameters: new { StockItemId = stockItemId, Quantity = quantity, UpdatedAt = updatedAt.ToUniversalTime() },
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
/// Performs oversell-proof, deadlock-free stock updates in deterministic big-endian <c>SkuId ASC</c> order
/// using PostgreSQL conditional <c>UPDATE ... WHERE (on_hand - reserved) >= @Quantity</c>.
/// </summary>
internal sealed class AtomicStockUpdater(
    IAtomicStockSqlSession sqlSession,
    TimeProvider timeProvider,
    ILogger<AtomicStockUpdater> logger,
    IBucketAllocator? bucketAllocator = null) : IAtomicStockUpdater
{
    private const string ReserveSavepointName = "orbit_reserve_stock";

    internal const string ConditionalReserveSql = """
        UPDATE inventory.stock_items
        SET reserved = reserved + @Quantity,
            updated_at = @UpdatedAt
        WHERE id = (
            SELECT si.id
            FROM inventory.stock_items si
            INNER JOIN inventory.warehouses w ON w.id = si.warehouse_id
            WHERE si.sku_id = @SkuId
              AND si.is_active = TRUE
              AND w.is_active = TRUE
              AND (si.on_hand - si.reserved) >= @Quantity
            ORDER BY w.is_default DESC, si.id ASC
            LIMIT 1
            FOR UPDATE
        )
          AND is_active = TRUE
          AND (on_hand - reserved) >= @Quantity
        RETURNING id AS StockItemId,
                  store_id AS StoreId,
                  sku_id AS SkuId,
                  on_hand AS OnHand,
                  reserved AS Reserved,
                  low_stock_threshold AS LowStockThreshold;
        """;

    internal const string StockDiagnosticSql = """
        SELECT (si.is_active AND w.is_active) AS IsActive,
               (si.on_hand - si.reserved) AS Available
        FROM inventory.stock_items si
        INNER JOIN inventory.warehouses w ON w.id = si.warehouse_id
        WHERE si.sku_id = @SkuId
        ORDER BY (si.is_active AND w.is_active) DESC, (si.on_hand - si.reserved) DESC, si.id ASC
        LIMIT 1;
        """;

    internal const string ConditionalCommitSql = """
        UPDATE inventory.stock_items
        SET on_hand = on_hand - @Quantity,
            reserved = reserved - @Quantity,
            updated_at = @UpdatedAt
        WHERE id = @StockItemId
          AND reserved >= @Quantity
          AND on_hand >= @Quantity;
        """;

    internal const string ConditionalReleaseSql = """
        UPDATE inventory.stock_items
        SET reserved = reserved - @Quantity,
            updated_at = @UpdatedAt
        WHERE id = @StockItemId
          AND reserved >= @Quantity;
        """;

    public Task<AtomicReserveResult> TryReserveAsync(
        IReadOnlyCollection<AtomicStockLineRequest> lines,
        CancellationToken cancellationToken) =>
        TryReserveAsync(Guid.Empty, lines, cancellationToken);

    public async Task<AtomicReserveResult> TryReserveAsync(
        Guid buyerId,
        IReadOnlyCollection<AtomicStockLineRequest> lines,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lines);

        if (lines.Count == 0)
        {
            throw new ArgumentException("At least one SKU line is required.", nameof(lines));
        }

        // Deterministic big-endian UUID order matching PostgreSQL ORDER BY sku_id ASC prevents circular wait deadlocks (AR-04).
        List<AtomicStockLineRequest> sortedLines = [.. lines.OrderBy(static l => l.SkuId)];
        for (int i = 1; i < sortedLines.Count; i++)
        {
            if (sortedLines[i].SkuId == sortedLines[i - 1].SkuId)
            {
                return AtomicReserveResult.Failure(
                    ReservationErrors.DuplicateSku,
                    sortedLines[i].SkuId,
                    sortedLines[i].Quantity.Value,
                    availableQuantity: 0);
            }
        }

        using Activity? activity = InventoryTelemetry.ActivitySource.StartActivity("inventory.atomic_stock.reserve");
        activity?.SetTag("orbit.inventory.sku_count", sortedLines.Count);

        DateTimeOffset now = timeProvider.GetUtcNow();
        bool useSavepoint = sqlSession.HasActiveTransaction;
        if (useSavepoint)
        {
            await sqlSession.CreateSavepointAsync(ReserveSavepointName, cancellationToken).ConfigureAwait(false);
        }

        List<ReservedStockItemSnapshot> reserved = new(sortedLines.Count);

        foreach (AtomicStockLineRequest line in sortedLines)
        {
            if (line.Quantity.IsZero)
            {
                await RollbackSavepointIfActiveAsync(useSavepoint, cancellationToken).ConfigureAwait(false);
                return AtomicReserveResult.Failure(
                    StockErrors.InvalidQuantity,
                    line.SkuId,
                    requestedQuantity: 0,
                    availableQuantity: 0);
            }

            if (bucketAllocator is not null)
            {
                ActiveFlashSaleRuleSnapshot? flashSaleRule = await bucketAllocator
                    .FindActiveRuleAsync(line.SkuId, now, cancellationToken)
                    .ConfigureAwait(false);

                if (flashSaleRule is not null)
                {
                    BucketReserveResult bucketResult = await bucketAllocator
                        .TryReserveAsync(flashSaleRule, buyerId, line.Quantity, now, cancellationToken)
                        .ConfigureAwait(false);

                    if (!bucketResult.Succeeded)
                    {
                        await RollbackSavepointIfActiveAsync(useSavepoint, cancellationToken).ConfigureAwait(false);
                        Error bucketError = bucketResult.Error ?? StockErrors.InsufficientStock;
                        activity?.SetTag("orbit.inventory.failed_sku_id", line.SkuId.Value);
                        activity?.SetTag("orbit.inventory.failure_code", bucketError.Code);

                        return AtomicReserveResult.Failure(
                            bucketError,
                            line.SkuId,
                            line.Quantity.Value,
                            bucketResult.AvailableQuantity);
                    }

                    int bucketAvailableAfter = bucketResult.AvailableQuantity;
                    reserved.Add(new ReservedStockItemSnapshot(
                        flashSaleRule.StockItemId,
                        flashSaleRule.StoreId,
                        flashSaleRule.SkuId,
                        line.Quantity.Value,
                        OnHand: bucketResult.Allocated,
                        ReservedAfter: bucketResult.ReservedAfter,
                        AvailableBefore: bucketAvailableAfter + line.Quantity.Value,
                        AvailableAfter: bucketAvailableAfter,
                        LowStockThreshold: 0,
                        FlashSaleRuleId: flashSaleRule.RuleId,
                        FlashSaleBucketId: bucketResult.BucketId));
                    continue;
                }
            }

            AtomicReserveSqlRow? updated = await sqlSession
                .ExecuteConditionalReserveAsync(
                    ConditionalReserveSql,
                    line.SkuId.Value,
                    line.Quantity.Value,
                    now,
                    cancellationToken)
                .ConfigureAwait(false);

            if (updated is null)
            {
                await RollbackSavepointIfActiveAsync(useSavepoint, cancellationToken).ConfigureAwait(false);

                StockDiagnosticSqlRow? diagnostic = await sqlSession
                    .QueryStockDiagnosticAsync(StockDiagnosticSql, line.SkuId.Value, cancellationToken)
                    .ConfigureAwait(false);

                Error failureError = diagnostic switch
                {
                    null => StockErrors.StockItemNotFound,
                    { IsActive: false } => StockErrors.StockItemInactive,
                    _ => StockErrors.InsufficientStock,
                };

                int available = diagnostic?.Available ?? 0;
                activity?.SetTag("orbit.inventory.failed_sku_id", line.SkuId.Value);
                activity?.SetTag("orbit.inventory.failure_code", failureError.Code);

                return AtomicReserveResult.Failure(
                    failureError,
                    line.SkuId,
                    line.Quantity.Value,
                    Math.Max(0, available));
            }

            int availableAfter = updated.OnHand - updated.Reserved;
            int availableBefore = availableAfter + line.Quantity.Value;

            reserved.Add(new ReservedStockItemSnapshot(
                StockItemId.From(updated.StockItemId),
                updated.StoreId,
                SkuId.From(updated.SkuId),
                line.Quantity.Value,
                updated.OnHand,
                updated.Reserved,
                availableBefore,
                availableAfter,
                updated.LowStockThreshold));
        }

        if (useSavepoint)
        {
            await sqlSession.ReleaseSavepointAsync(ReserveSavepointName, cancellationToken).ConfigureAwait(false);
        }

        return AtomicReserveResult.Success(reserved);
    }

    public async Task<Result> TryCommitAsync(
        IReadOnlyCollection<AtomicStockItemLine> lines,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lines);

        if (lines.Count == 0)
        {
            return ReservationErrors.EmptyLines;
        }

        using Activity? activity = InventoryTelemetry.ActivitySource.StartActivity("inventory.atomic_stock.commit");
        activity?.SetTag("orbit.inventory.sku_count", lines.Count);

        DateTimeOffset now = timeProvider.GetUtcNow();
        foreach (AtomicStockItemLine line in lines
            .OrderBy(static l => l.SkuId)
            .ThenBy(static l => l.FlashSaleBucketId?.Value ?? Guid.Empty))
        {
            if (line.FlashSaleBucketId is not null)
            {
                if (bucketAllocator is null)
                {
                    return StockErrors.InsufficientReservedStock;
                }

                Result bucketCommit = await bucketAllocator
                    .TryCommitAsync(line.FlashSaleBucketId, line.Quantity, now, cancellationToken)
                    .ConfigureAwait(false);

                if (bucketCommit.IsFailure)
                {
                    InventoryTelemetry.AtomicStockTransitionRejected(
                        logger,
                        "commit_bucket",
                        line.StockItemId.Value,
                        line.SkuId.Value,
                        line.Quantity.Value);
                    return bucketCommit;
                }

                continue;
            }

            int affected = await sqlSession
                .ExecuteConditionalCommitAsync(
                    ConditionalCommitSql,
                    line.StockItemId.Value,
                    line.Quantity.Value,
                    now,
                    cancellationToken)
                .ConfigureAwait(false);

            if (affected != 1)
            {
                InventoryTelemetry.AtomicStockTransitionRejected(
                    logger,
                    "commit",
                    line.StockItemId.Value,
                    line.SkuId.Value,
                    line.Quantity.Value);
                return StockErrors.InsufficientReservedStock;
            }
        }

        return Result.Success();
    }

    public async Task<Result> TryReleaseAsync(
        IReadOnlyCollection<AtomicStockItemLine> lines,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lines);

        if (lines.Count == 0)
        {
            return ReservationErrors.EmptyLines;
        }

        using Activity? activity = InventoryTelemetry.ActivitySource.StartActivity("inventory.atomic_stock.release");
        activity?.SetTag("orbit.inventory.sku_count", lines.Count);

        DateTimeOffset now = timeProvider.GetUtcNow();
        foreach (AtomicStockItemLine line in lines
            .OrderBy(static l => l.SkuId)
            .ThenBy(static l => l.FlashSaleBucketId?.Value ?? Guid.Empty))
        {
            if (line.FlashSaleBucketId is not null && line.FlashSaleRuleId is not null)
            {
                if (bucketAllocator is null)
                {
                    return StockErrors.InsufficientReservedStock;
                }

                Result bucketRelease = await bucketAllocator
                    .TryReleaseAsync(
                        line.FlashSaleRuleId,
                        line.FlashSaleBucketId,
                        line.BuyerId ?? Guid.Empty,
                        line.Quantity,
                        now,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (bucketRelease.IsFailure)
                {
                    InventoryTelemetry.AtomicStockTransitionRejected(
                        logger,
                        "release_bucket",
                        line.StockItemId.Value,
                        line.SkuId.Value,
                        line.Quantity.Value);
                    return bucketRelease;
                }

                continue;
            }

            int affected = await sqlSession
                .ExecuteConditionalReleaseAsync(
                    ConditionalReleaseSql,
                    line.StockItemId.Value,
                    line.Quantity.Value,
                    now,
                    cancellationToken)
                .ConfigureAwait(false);

            if (affected != 1)
            {
                InventoryTelemetry.AtomicStockTransitionRejected(
                    logger,
                    "release",
                    line.StockItemId.Value,
                    line.SkuId.Value,
                    line.Quantity.Value);
                return StockErrors.InsufficientReservedStock;
            }
        }

        return Result.Success();
    }

    private async Task RollbackSavepointIfActiveAsync(bool useSavepoint, CancellationToken cancellationToken)
    {
        if (!useSavepoint)
        {
            return;
        }

        await sqlSession.RollbackToSavepointAsync(ReserveSavepointName, cancellationToken).ConfigureAwait(false);
        await sqlSession.ReleaseSavepointAsync(ReserveSavepointName, cancellationToken).ConfigureAwait(false);
    }
}
