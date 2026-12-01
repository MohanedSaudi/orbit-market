using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.Modules.Inventory.Contracts;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Infrastructure.Jobs;
using Orbit.Modules.Inventory.IntegrationTests.Fixtures;

namespace Orbit.Modules.Inventory.IntegrationTests;

[Collection(InventoryIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class InventoryConcurrencyIntegrationTests(InventoryIntegrationFixture fixture)
{
    private const string InsufficientStockCode = "Inventory.Stock.InsufficientStock";

    [Fact]
    public async Task ReserveStock_100ConcurrentBuyersOn1Unit_AllowsExactly1AndRejects99()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid skuId = Guid.CreateVersion7();
        await fixture.SeedStockItemAsync(Guid.CreateVersion7(), skuId, onHand: 1, ct);

        ReserveStockResultDto[] results = await RunSynchronizedAsync(
            100,
            _ => ReserveInNewScopeAsync([new(skuId, 1)], ct),
            ct);

        ReserveStockResultDto[] winners = [.. results.Where(static r => r.Succeeded)];
        ReserveStockResultDto[] losers = [.. results.Where(static r => !r.Succeeded)];

        Assert.Single(winners);
        Assert.Equal(99, losers.Length);
        Assert.NotNull(winners[0].ReservationId);
        Assert.Equal(InventoryIntegrationFixture.BaseUtcNow.AddMinutes(10), winners[0].ExpiresAt);
        Assert.All(losers, r =>
        {
            Assert.Equal(InsufficientStockCode, r.ErrorCode);
            Assert.Equal(skuId, r.FailedSkuId);
        });

        StockItemDto stock = await fixture.GetRequiredStockAsync(skuId, ct);
        Assert.Equal((1, 1, 0), (stock.OnHand, stock.Reserved, stock.Available));
        Assert.Equal(1, await fixture.QueryCountAsync("SELECT COUNT(*) FROM inventory.reservations WHERE status = 'Active';", null, ct));
        Assert.Equal(1, await fixture.QueryCountAsync("SELECT COUNT(*) FROM inventory.outbox_messages WHERE type = @Type;", new { Type = InventoryEventTypes.StockReserved }, ct));
        Assert.Equal(99, await fixture.QueryCountAsync("SELECT COUNT(*) FROM inventory.outbox_messages WHERE type = @Type;", new { Type = InventoryEventTypes.StockReservationFailed }, ct));
    }

    [Fact]
    public async Task ExpireReservations_After10MinuteTtl_RestoresStockTo1AndEmitsExpiredEvent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid skuId = Guid.CreateVersion7();
        await fixture.SeedStockItemAsync(Guid.CreateVersion7(), skuId, onHand: 1, ct);

        ReserveStockResultDto reserved = await ReserveInNewScopeAsync([new(skuId, 1)], ct);
        Assert.True(reserved.Succeeded);
        Guid reservationId = Assert.NotNull(reserved.ReservationId);

        fixture.Clock.Advance(TimeSpan.FromMinutes(9) + TimeSpan.FromSeconds(59));
        ExpireReservationsJobResult early = await RunExpireJobAsync(ct);
        Assert.Equal((0, 0), (early.TotalExpired, early.TotalUnitsReleased));

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        ExpireReservationsJobResult expired = await RunExpireJobAsync(ct);
        Assert.Equal((1, 1), (expired.TotalExpired, expired.TotalUnitsReleased));

        StockItemDto stock = await fixture.GetRequiredStockAsync(skuId, ct);
        Assert.Equal((1, 0, 1), (stock.OnHand, stock.Reserved, stock.Available));

        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            ReservationDto? dto = await scope.ServiceProvider.GetRequiredService<IInventoryApi>().GetReservationAsync(reservationId, ct);
            Assert.NotNull(dto);
            Assert.Equal("Expired", dto.Status);
            Assert.Equal(InventoryIntegrationFixture.BaseUtcNow.AddMinutes(10), dto.ExpiredAt);
        }

        Assert.Equal(1, await fixture.QueryCountAsync(
            "SELECT COUNT(*) FROM inventory.outbox_messages WHERE type = @Type AND aggregate_id = @Id;",
            new { Type = InventoryEventTypes.ReservationExpired, Id = reservationId.ToString("D") },
            ct));
        Assert.True((await ReserveInNewScopeAsync([new(skuId, 1)], ct)).Succeeded);
    }

    [Fact]
    public async Task ReserveStock_ConcurrentOppositeOrderMultiSku_PreventsDeadlocksAndRollsBackPartialUpdates()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid storeId = Guid.CreateVersion7();
        Guid skuA = Guid.CreateVersion7();
        Guid skuB = Guid.CreateVersion7();
        await fixture.SeedStockItemAsync(storeId, skuA, onHand: 20, ct);
        await fixture.SeedStockItemAsync(storeId, skuB, onHand: 1, ct);

        ReserveStockResultDto[] results = await RunSynchronizedAsync(
            20,
            i => ReserveInNewScopeAsync(i % 2 == 0 ? [new(skuA, 1), new(skuB, 1)] : [new(skuB, 1), new(skuA, 1)], ct),
            ct);

        Assert.Single(results, static r => r.Succeeded);
        Assert.Equal(19, results.Count(r => !r.Succeeded && r.ErrorCode == InsufficientStockCode && r.FailedSkuId == skuB));

        StockItemDto stockA = await fixture.GetRequiredStockAsync(skuA, ct);
        StockItemDto stockB = await fixture.GetRequiredStockAsync(skuB, ct);
        Assert.Equal((1, 19), (stockA.Reserved, stockA.Available));
        Assert.Equal((1, 0), (stockB.Reserved, stockB.Available));
    }

    [Fact]
    public async Task ExpireReservationsJob_ConcurrentReplicas_ExpiresEachReservationExactlyOnce()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid skuId = Guid.CreateVersion7();
        await fixture.SeedStockItemAsync(Guid.CreateVersion7(), skuId, onHand: 10, ct);

        for (int i = 0; i < 10; i++)
        {
            Assert.True((await ReserveInNewScopeAsync([new(skuId, 1)], ct)).Succeeded);
        }

        fixture.Clock.Advance(TimeSpan.FromMinutes(10));
        ExpireReservationsOptions smallBatch = new() { BatchSize = 3, MaxBatchesPerRun = 20 };

        ExpireReservationsJobResult[] results = await RunSynchronizedAsync(
            2,
            _ => new ExpireReservationsJob(fixture.ScopeFactory, smallBatch, NullLogger<ExpireReservationsJob>.Instance).ExecuteAsync(ct),
            ct);

        Assert.Equal(10, results.Sum(static r => r.TotalExpired));
        Assert.Equal(10, results.Sum(static r => r.TotalUnitsReleased));

        StockItemDto stock = await fixture.GetRequiredStockAsync(skuId, ct);
        Assert.Equal((0, 10), (stock.Reserved, stock.Available));
        Assert.Equal(10, await fixture.QueryCountAsync(
            "SELECT COUNT(*) FROM inventory.outbox_messages WHERE type = @Type;",
            new { Type = InventoryEventTypes.ReservationExpired },
            ct));
    }

    private async Task<ReserveStockResultDto> ReserveInNewScopeAsync(IReadOnlyList<ReserveStockLineRequestDto> lines, CancellationToken ct)
    {
        await using AsyncServiceScope scope = fixture.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IInventoryApi>()
            .ReserveStockAsync(new ReserveStockRequestDto(Guid.CreateVersion7(), Guid.CreateVersion7(), lines), ct);
    }

    private async Task<ExpireReservationsJobResult> RunExpireJobAsync(CancellationToken ct)
    {
        await using AsyncServiceScope scope = fixture.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ExpireReservationsJob>().ExecuteAsync(ct);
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
