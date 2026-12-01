using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Domain.StockItems;
using Orbit.Modules.Inventory.Infrastructure.StockItems;

namespace Orbit.Modules.Inventory.Application.Tests.StockItems;

public sealed class AtomicStockUpdaterTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task TryReserveAsync_SortsSkusInDeterministicBigEndianOrder_AndUsesConditionalUpdateGuard()
    {
        // First two UUIDs intentionally diverge between .NET Guid.CompareTo (little-endian Data1)
        // and PostgreSQL big-endian UUID ORDER BY sku_id ASC.
        SkuId skuSmallestBigEndian = SkuId.From(Guid.Parse("00000001-0000-7000-8000-000000000001"));
        SkuId skuMiddleBigEndian = SkuId.From(Guid.Parse("01000000-0000-7000-8000-000000000001"));
        SkuId skuLargestBigEndian = SkuId.From(Guid.Parse("ff000000-0000-7000-8000-000000000001"));

        Guid storeId = Guid.CreateVersion7(BaseTime);
        FakeTimeProvider clock = new(BaseTime);
        SpyAtomicStockSqlSession session = new();

        foreach (SkuId sku in new[] { skuSmallestBigEndian, skuMiddleBigEndian, skuLargestBigEndian })
        {
            session.Seed(new SpyAtomicStockSqlSession.SimulatedRow
            {
                StockItemId = StockItemId.New(clock).Value,
                StoreId = storeId,
                SkuId = sku.Value,
                OnHand = 10,
                Reserved = 0,
                LowStockThreshold = 2,
            });
        }

        AtomicStockUpdater updater = new(session, clock, NullLogger<AtomicStockUpdater>.Instance);

        // Pass SKUs out of order
        AtomicStockLineRequest[] request =
        [
            new(skuLargestBigEndian, Quantity.CreatePositive(1).Value),
            new(skuSmallestBigEndian, Quantity.CreatePositive(2).Value),
            new(skuMiddleBigEndian, Quantity.CreatePositive(3).Value),
        ];

        AtomicReserveResult result = await updater.TryReserveAsync(request, TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(
            [skuSmallestBigEndian.Value, skuMiddleBigEndian.Value, skuLargestBigEndian.Value],
            session.ReserveSkuExecutionOrder);
        Assert.Equal(
            [skuSmallestBigEndian, skuMiddleBigEndian, skuLargestBigEndian],
            result.ReservedItems.Select(static r => r.SkuId).ToArray());

        // Verify SQL enforces conditional (on_hand - reserved) >= @Quantity and single-row FOR UPDATE targeting
        Assert.All(session.ExecutedSqlStatements, static sql =>
        {
            Assert.Contains("(on_hand - reserved) >= @Quantity", sql, StringComparison.Ordinal);
            Assert.Contains("reserved = reserved + @Quantity", sql, StringComparison.Ordinal);
            Assert.Contains("FOR UPDATE", sql, StringComparison.Ordinal);
        });

        Assert.Equal(["SAVEPOINT:orbit_reserve_stock", "RELEASE:orbit_reserve_stock"], session.SavepointEvents);
    }

    [Fact]
    public async Task TryReserveAsync_WhenSecondSkuHasInsufficientStock_RollsBackEarlierSkuAndReportsFailure()
    {
        SkuId sku1 = SkuId.From(Guid.Parse("00000001-0000-7000-8000-000000000001"));
        SkuId sku2 = SkuId.From(Guid.Parse("00000002-0000-7000-8000-000000000002"));
        Guid storeId = Guid.CreateVersion7(BaseTime);
        FakeTimeProvider clock = new(BaseTime);
        SpyAtomicStockSqlSession session = new();

        session.Seed(new SpyAtomicStockSqlSession.SimulatedRow
        {
            StockItemId = StockItemId.New(clock).Value,
            StoreId = storeId,
            SkuId = sku1.Value,
            OnHand = 5,
            Reserved = 0,
            LowStockThreshold = 1,
        });
        session.Seed(new SpyAtomicStockSqlSession.SimulatedRow
        {
            StockItemId = StockItemId.New(clock).Value,
            StoreId = storeId,
            SkuId = sku2.Value,
            OnHand = 2,
            Reserved = 1, // only 1 available
            LowStockThreshold = 1,
        });

        AtomicStockUpdater updater = new(session, clock, NullLogger<AtomicStockUpdater>.Instance);

        AtomicReserveResult result = await updater.TryReserveAsync(
            [
                new(sku2, Quantity.CreatePositive(2).Value),
                new(sku1, Quantity.CreatePositive(2).Value),
            ],
            TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Equal(StockErrors.InsufficientStock, result.Error);
        Assert.Equal(sku2, result.FailedSkuId);
        Assert.Equal(2, result.RequestedQuantity);
        Assert.Equal(1, result.AvailableQuantity);

        // Earlier SKU update must be rolled back via savepoint
        Assert.Equal(0, session.GetBySku(sku1.Value).Reserved);
        Assert.Equal(1, session.GetBySku(sku2.Value).Reserved);
        Assert.Equal(
            ["SAVEPOINT:orbit_reserve_stock", "ROLLBACK:orbit_reserve_stock", "RELEASE:orbit_reserve_stock"],
            session.SavepointEvents);
    }

    [Fact]
    public async Task TryReserveAsync_DiagnosesInactiveAndMissingSkus()
    {
        SkuId inactiveSku = SkuId.From(Guid.Parse("00000001-0000-7000-8000-000000000001"));
        SkuId missingSku = SkuId.From(Guid.Parse("00000002-0000-7000-8000-000000000002"));
        FakeTimeProvider clock = new(BaseTime);
        SpyAtomicStockSqlSession session = new();

        session.Seed(new SpyAtomicStockSqlSession.SimulatedRow
        {
            StockItemId = StockItemId.New(clock).Value,
            StoreId = Guid.CreateVersion7(BaseTime),
            SkuId = inactiveSku.Value,
            OnHand = 10,
            Reserved = 0,
            IsActive = false,
        });

        AtomicStockUpdater updater = new(session, clock, NullLogger<AtomicStockUpdater>.Instance);

        AtomicReserveResult inactiveResult = await updater.TryReserveAsync(
            [new(inactiveSku, Quantity.CreatePositive(1).Value)],
            TestContext.Current.CancellationToken);
        Assert.False(inactiveResult.Succeeded);
        Assert.Equal(StockErrors.StockItemInactive, inactiveResult.Error);
        Assert.Equal(inactiveSku, inactiveResult.FailedSkuId);

        AtomicReserveResult missingResult = await updater.TryReserveAsync(
            [new(missingSku, Quantity.CreatePositive(1).Value)],
            TestContext.Current.CancellationToken);
        Assert.False(missingResult.Succeeded);
        Assert.Equal(StockErrors.StockItemNotFound, missingResult.Error);
        Assert.Equal(missingSku, missingResult.FailedSkuId);
        Assert.Equal(0, missingResult.AvailableQuantity);
    }

    [Fact]
    public async Task TryReserveAsync_FlagsCrossedLowStockThresholdOnlyWhenCrossingDownward()
    {
        SkuId sku = SkuId.From(Guid.Parse("00000001-0000-7000-8000-000000000001"));
        FakeTimeProvider clock = new(BaseTime);
        SpyAtomicStockSqlSession session = new();

        session.Seed(new SpyAtomicStockSqlSession.SimulatedRow
        {
            StockItemId = StockItemId.New(clock).Value,
            StoreId = Guid.CreateVersion7(BaseTime),
            SkuId = sku.Value,
            OnHand = 5,
            Reserved = 0,
            LowStockThreshold = 3,
        });

        AtomicStockUpdater updater = new(session, clock, NullLogger<AtomicStockUpdater>.Instance);

        // 5 -> 3 crosses threshold (5 > 3 and 3 <= 3)
        AtomicReserveResult first = await updater.TryReserveAsync(
            [new(sku, Quantity.CreatePositive(2).Value)],
            TestContext.Current.CancellationToken);
        Assert.True(first.Succeeded);
        Assert.True(first.ReservedItems[0].CrossedLowStockThreshold);

        // 3 -> 2 does NOT re-cross threshold (3 <= 3 already)
        AtomicReserveResult second = await updater.TryReserveAsync(
            [new(sku, Quantity.CreatePositive(1).Value)],
            TestContext.Current.CancellationToken);
        Assert.True(second.Succeeded);
        Assert.False(second.ReservedItems[0].CrossedLowStockThreshold);
    }

    [Fact]
    public async Task TryCommitAsync_And_TryReleaseAsync_ExecuteInSkuIdAscOrder_WithConditionalGuards()
    {
        SkuId skuLow = SkuId.From(Guid.Parse("00000001-0000-7000-8000-000000000001"));
        SkuId skuHigh = SkuId.From(Guid.Parse("00000002-0000-7000-8000-000000000002"));
        FakeTimeProvider clock = new(BaseTime);
        StockItemId itemLow = StockItemId.New(clock);
        StockItemId itemHigh = StockItemId.New(clock);

        SpyAtomicStockSqlSession session = new();
        session.Seed(new SpyAtomicStockSqlSession.SimulatedRow
        {
            StockItemId = itemLow.Value,
            StoreId = Guid.CreateVersion7(BaseTime),
            SkuId = skuLow.Value,
            OnHand = 10,
            Reserved = 4,
        });
        session.Seed(new SpyAtomicStockSqlSession.SimulatedRow
        {
            StockItemId = itemHigh.Value,
            StoreId = Guid.CreateVersion7(BaseTime),
            SkuId = skuHigh.Value,
            OnHand = 10,
            Reserved = 5,
        });

        AtomicStockUpdater updater = new(session, clock, NullLogger<AtomicStockUpdater>.Instance);

        // Pass high before low -> must execute low then high
        Result commitResult = await updater.TryCommitAsync(
            [
                new(itemHigh, skuHigh, Quantity.CreatePositive(2).Value),
                new(itemLow, skuLow, Quantity.CreatePositive(1).Value),
            ],
            TestContext.Current.CancellationToken);

        Assert.True(commitResult.IsSuccess);
        Assert.Equal([itemLow.Value, itemHigh.Value], session.CommitStockItemExecutionOrder);
        Assert.Equal(9, session.GetBySku(skuLow.Value).OnHand);
        Assert.Equal(3, session.GetBySku(skuLow.Value).Reserved);
        Assert.Equal(8, session.GetBySku(skuHigh.Value).OnHand);
        Assert.Equal(3, session.GetBySku(skuHigh.Value).Reserved);

        Result releaseResult = await updater.TryReleaseAsync(
            [
                new(itemHigh, skuHigh, Quantity.CreatePositive(3).Value),
                new(itemLow, skuLow, Quantity.CreatePositive(2).Value),
            ],
            TestContext.Current.CancellationToken);

        Assert.True(releaseResult.IsSuccess);
        Assert.Equal([itemLow.Value, itemHigh.Value], session.ReleaseStockItemExecutionOrder);
        Assert.Equal(9, session.GetBySku(skuLow.Value).OnHand);
        Assert.Equal(1, session.GetBySku(skuLow.Value).Reserved);
        Assert.Equal(0, session.GetBySku(skuHigh.Value).Reserved);

        // Releasing more than reserved fails with InsufficientReservedStock
        Result overRelease = await updater.TryReleaseAsync(
            [new(itemHigh, skuHigh, Quantity.CreatePositive(1).Value)],
            TestContext.Current.CancellationToken);
        Assert.True(overRelease.IsFailure);
        Assert.Equal(StockErrors.InsufficientReservedStock, overRelease.Error);
    }
}
