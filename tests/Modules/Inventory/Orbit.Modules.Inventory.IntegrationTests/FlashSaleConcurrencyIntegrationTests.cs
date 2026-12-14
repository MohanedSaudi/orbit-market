using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.FlashSales.ConfigureFlashSale;
using Orbit.Modules.Inventory.Application.FlashSales.GetFlashSale;
using Orbit.Modules.Inventory.Contracts;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Inventory.Infrastructure.Jobs;
using Orbit.Modules.Inventory.IntegrationTests.Fixtures;

namespace Orbit.Modules.Inventory.IntegrationTests;

[Collection(InventoryIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class FlashSaleConcurrencyIntegrationTests(InventoryIntegrationFixture fixture)
{
    private const string PurchaseLimitExceededCode = "Inventory.FlashSale.PurchaseLimitExceeded";

    [Fact]
    public async Task ReserveStock_FlashSaleLimit2_RejectsReserve3AndConcurrentSameBuyerExcessWithZeroLeak()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid storeId = Guid.CreateVersion7();
        Guid skuId = Guid.CreateVersion7();
        Guid stockItemId = await fixture.SeedStockItemAsync(storeId, skuId, onHand: 40, ct);

        FlashSaleRuleDto rule = await ConfigureFlashSaleAsync(
            stockItemId,
            maxPerBuyer: 2,
            totalAllocated: 40,
            bucketCount: 8,
            ct);

        Assert.Equal(8, rule.Buckets.Count);

        // US-INV-03 acceptance criterion: limit 2, try to reserve 3 -> limit error and 0 units reserved
        Guid buyerA = Guid.CreateVersion7();
        ReserveStockResultDto rejected = await ReserveAsync(buyerA, [new(skuId, 3)], ct);

        Assert.False(rejected.Succeeded);
        Assert.Equal(PurchaseLimitExceededCode, rejected.ErrorCode);
        Assert.Equal(skuId, rejected.FailedSkuId);
        Assert.Equal(0, await fixture.QueryCountAsync(
            "SELECT COALESCE(SUM(reserved), 0)::integer FROM inventory.flash_sale_buckets WHERE flash_sale_rule_id = @RuleId;",
            new { RuleId = rule.FlashSaleRuleId },
            ct));
        Assert.Equal(0, await fixture.QueryCountAsync(
            "SELECT COALESCE(SUM(reserved_quantity), 0)::integer FROM inventory.flash_sale_buyer_usages WHERE flash_sale_rule_id = @RuleId;",
            new { RuleId = rule.FlashSaleRuleId },
            ct));

        // Same buyer racing 10 concurrent reservations of 2 units each -> exactly 1 succeeds (total == 2)
        ReserveStockResultDto[] raceResults = await RunSynchronizedAsync(
            10,
            _ => ReserveAsync(buyerA, [new(skuId, 2)], ct),
            ct);

        Assert.Single(raceResults, static r => r.Succeeded);
        Assert.Equal(9, raceResults.Count(static r => !r.Succeeded && r.ErrorCode == PurchaseLimitExceededCode));
        Assert.Equal(2, await fixture.QueryCountAsync(
            "SELECT COALESCE(SUM(reserved), 0)::integer FROM inventory.flash_sale_buckets WHERE flash_sale_rule_id = @RuleId;",
            new { RuleId = rule.FlashSaleRuleId },
            ct));
        Assert.Equal(2, await fixture.QueryCountAsync(
            "SELECT reserved_quantity FROM inventory.flash_sale_buyer_usages WHERE flash_sale_rule_id = @RuleId AND buyer_id = @BuyerId;",
            new { RuleId = rule.FlashSaleRuleId, BuyerId = buyerA },
            ct));
    }

    [Fact]
    public async Task ReserveStock_HighConcurrencyFlashDrop_DistributesAcrossNBucketsWithoutHotRowContention()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid storeId = Guid.CreateVersion7();
        Guid skuId = Guid.CreateVersion7();
        Guid stockItemId = await fixture.SeedStockItemAsync(storeId, skuId, onHand: 80, ct);

        FlashSaleRuleDto rule = await ConfigureFlashSaleAsync(
            stockItemId,
            maxPerBuyer: 2,
            totalAllocated: 80,
            bucketCount: 16,
            ct);

        // 60 concurrent distinct buyers reserving 1 unit each across 16 sharded buckets
        ReserveStockResultDto[] results = await RunSynchronizedAsync(
            60,
            _ => ReserveAsync(Guid.CreateVersion7(), [new(skuId, 1)], ct),
            ct);

        Assert.All(results, static r => Assert.True(r.Succeeded));
        Assert.Equal(60, await fixture.QueryCountAsync(
            "SELECT COALESCE(SUM(reserved), 0)::integer FROM inventory.flash_sale_buckets WHERE flash_sale_rule_id = @RuleId;",
            new { RuleId = rule.FlashSaleRuleId },
            ct));

        // Reservations must distribute across many distinct shards (not serialized onto 1 bucket)
        int bucketsUsed = await fixture.QueryCountAsync(
            "SELECT COUNT(*)::integer FROM inventory.flash_sale_buckets WHERE flash_sale_rule_id = @RuleId AND reserved > 0;",
            new { RuleId = rule.FlashSaleRuleId },
            ct);
        Assert.True(bucketsUsed >= 8, $"Expected reservations distributed across >= 8 buckets, got {bucketsUsed}.");

        // stock_items row was untouched during the flash-sale burst (zero hot-row lock contention)
        StockItemDto stockAfter = await fixture.GetRequiredStockAsync(skuId, ct);
        Assert.Equal((0, 0, 0), (stockAfter.OnHand, stockAfter.Reserved, stockAfter.Available));

        // Verify GetFlashSale Dapper read reflects live bucket totals
        await using AsyncServiceScope scope = fixture.CreateScope();
        Result<FlashSaleRuleDto> readResult = await scope.ServiceProvider
            .GetRequiredService<IDispatcher>()
            .SendAsync(new GetFlashSaleQuery(skuId), ct);

        Assert.True(readResult.IsSuccess);
        Assert.Equal(60, readResult.Value.Buckets.Sum(static b => b.Reserved));
        Assert.Equal(20, readResult.Value.Buckets.Sum(static b => b.Available));
    }

    [Fact]
    public async Task FlashSaleLifecycle_CommitKeepsBuyerUsage_WhileReleaseAndExpiryRestoreQuotaAndBucketStock()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid storeId = Guid.CreateVersion7();
        Guid skuId = Guid.CreateVersion7();
        Guid stockItemId = await fixture.SeedStockItemAsync(storeId, skuId, onHand: 20, ct);

        FlashSaleRuleDto rule = await ConfigureFlashSaleAsync(
            stockItemId,
            maxPerBuyer: 2,
            totalAllocated: 20,
            bucketCount: 4,
            ct);

        Guid buyerCommit = Guid.CreateVersion7();
        ReserveStockResultDto commitHold = await ReserveAsync(buyerCommit, [new(skuId, 2)], ct);
        Assert.True(commitHold.Succeeded);

        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            ReservationOperationResultDto commitRes = await scope.ServiceProvider
                .GetRequiredService<IInventoryApi>()
                .CommitReservationAsync(commitHold.ReservationId!.Value, ct);
            Assert.True(commitRes.Succeeded);
        }

        // Committed units remain counted against buyerCommit's limit
        ReserveStockResultDto secondAttempt = await ReserveAsync(buyerCommit, [new(skuId, 1)], ct);
        Assert.False(secondAttempt.Succeeded);
        Assert.Equal(PurchaseLimitExceededCode, secondAttempt.ErrorCode);
        Assert.Equal(2, await fixture.QueryCountAsync(
            "SELECT COALESCE(SUM(committed), 0)::integer FROM inventory.flash_sale_buckets WHERE flash_sale_rule_id = @RuleId;",
            new { RuleId = rule.FlashSaleRuleId },
            ct));

        // Release frees bucket stock and restores buyer quota
        Guid buyerRelease = Guid.CreateVersion7();
        ReserveStockResultDto releaseHold = await ReserveAsync(buyerRelease, [new(skuId, 2)], ct);
        Assert.True(releaseHold.Succeeded);

        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            ReservationOperationResultDto relRes = await scope.ServiceProvider
                .GetRequiredService<IInventoryApi>()
                .ReleaseReservationAsync(releaseHold.ReservationId!.Value, "Buyer cancelled", ct);
            Assert.True(relRes.Succeeded);
        }

        Assert.True((await ReserveAsync(buyerRelease, [new(skuId, 2)], ct)).Succeeded);

        // Expire after 10-minute TTL frees bucket stock and restores buyer quota
        fixture.Clock.Advance(TimeSpan.FromMinutes(10));
        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            ExpireReservationsJobResult expired = await scope.ServiceProvider
                .GetRequiredService<ExpireReservationsJob>()
                .ExecuteAsync(ct);
            Assert.Equal((1, 2), (expired.TotalExpired, expired.TotalUnitsReleased));
        }

        Assert.Equal(0, await fixture.QueryCountAsync(
            "SELECT COALESCE(SUM(reserved), 0)::integer FROM inventory.flash_sale_buckets WHERE flash_sale_rule_id = @RuleId;",
            new { RuleId = rule.FlashSaleRuleId },
            ct));
        Assert.True((await ReserveAsync(buyerRelease, [new(skuId, 2)], ct)).Succeeded);
    }

    [Fact]
    public async Task ReserveStock_ExhaustionContentionAcrossShardedBuckets_NeverDeadlocks()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const int waves = 3;
        const int totalAllocated = 6;
        const int concurrentBuyers = 40;

        for (int wave = 0; wave < waves; wave++)
        {
            await fixture.ResetDatabaseAsync(ct);

            Guid storeId = Guid.CreateVersion7();
            Guid skuId = Guid.CreateVersion7();
            Guid stockItemId = await fixture.SeedStockItemAsync(storeId, skuId, onHand: totalAllocated, ct);

            FlashSaleRuleDto rule = await ConfigureFlashSaleAsync(
                stockItemId,
                maxPerBuyer: 2,
                totalAllocated: totalAllocated,
                bucketCount: 4,
                ct);

            ReserveStockResultDto[] results = await RunSynchronizedAsync(
                concurrentBuyers,
                _ => ReserveAsync(Guid.CreateVersion7(), [new(skuId, 1)], ct),
                ct);

            Assert.Equal(totalAllocated, results.Count(static r => r.Succeeded));
            Assert.Equal(
                concurrentBuyers - totalAllocated,
                results.Count(static r => !r.Succeeded && r.ErrorCode == "Inventory.Stock.InsufficientStock"));

            Assert.Equal(totalAllocated, await fixture.QueryCountAsync(
                "SELECT COALESCE(SUM(reserved), 0)::integer FROM inventory.flash_sale_buckets WHERE flash_sale_rule_id = @RuleId;",
                new { RuleId = rule.FlashSaleRuleId },
                ct));
            Assert.Equal(totalAllocated, await fixture.QueryCountAsync(
                "SELECT COALESCE(SUM(reserved_quantity), 0)::integer FROM inventory.flash_sale_buyer_usages WHERE flash_sale_rule_id = @RuleId;",
                new { RuleId = rule.FlashSaleRuleId },
                ct));
        }
    }

    private async Task<FlashSaleRuleDto> ConfigureFlashSaleAsync(
        Guid stockItemId,
        int maxPerBuyer,
        int totalAllocated,
        int bucketCount,
        CancellationToken ct)
    {
        await using AsyncServiceScope scope = fixture.CreateScope();
        DateTimeOffset now = fixture.Clock.GetUtcNow();
        Result<FlashSaleRuleDto> result = await scope.ServiceProvider
            .GetRequiredService<IDispatcher>()
            .SendAsync(
                new ConfigureFlashSaleCommand(
                    stockItemId,
                    ActorUserId: Guid.CreateVersion7(),
                    IsAdmin: true,
                    MaxPerBuyer: maxPerBuyer,
                    TotalAllocated: totalAllocated,
                    BucketCount: bucketCount,
                    StartsAt: now,
                    EndsAt: now.AddHours(2)),
                ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Description : null);
        return result.Value;
    }

    private async Task<ReserveStockResultDto> ReserveAsync(
        Guid buyerId,
        IReadOnlyList<ReserveStockLineRequestDto> lines,
        CancellationToken ct)
    {
        await using AsyncServiceScope scope = fixture.CreateScope();
        return await scope.ServiceProvider
            .GetRequiredService<IInventoryApi>()
            .ReserveStockAsync(new ReserveStockRequestDto(Guid.CreateVersion7(), buyerId, lines), ct);
    }

    private static Task<T[]> RunSynchronizedAsync<T>(int count, Func<int, Task<T>> action, CancellationToken ct)
    {
        TaskCompletionSource startGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int ready = 0;
        return Task.WhenAll(Enumerable.Range(0, count).Select(i => Task.Run(async () =>
        {
            if (Interlocked.Increment(ref ready) == count)
            {
                startGate.TrySetResult();
            }

            await startGate.Task;
            return await action(i);
        }, ct)));
    }
}
