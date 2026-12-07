using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Contracts;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Infrastructure.Jobs;
using Orbit.Modules.Pricing.IntegrationTests.Fixtures;

namespace Orbit.Modules.Pricing.IntegrationTests;

[Collection(PricingIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class PromotionBudgetAndExpiryIntegrationTests(PricingIntegrationFixture fixture)
{
    private const string BudgetExhaustedCode = "Pricing.Promotion.BudgetExhausted";
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task ReservePromotionBudgets_ConcurrentContentionAndMultiPromoOppositeOrder_NeverExceedsCapOrDeadlocks()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid storeId = Guid.CreateVersion7(PricingIntegrationFixture.BaseUtcNow);
        DateTimeOffset starts = PricingIntegrationFixture.BaseUtcNow.AddHours(-1);
        DateTimeOffset ends = PricingIntegrationFixture.BaseUtcNow.AddHours(12);

        // Single-promotion contention: 50 parallel 5,000-minor-unit reservations against 100,000 cap -> 20 win, 30 fail.
        Guid promoCapId = await fixture.SeedPromotionAsync(storeId, "Vendor Cap 1000 EGP", 100_000, starts, ends, ct);
        ReservePromotionBudgetsResultDto[] singleResults = await PricingIntegrationFixture.RunConcurrentAsync(
            50,
            _ => ReserveBudgetInNewScopeAsync(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                [new(promoCapId, 5_000, "EGP")],
                ct),
            ct);

        Assert.Equal(20, singleResults.Count(static r => r.Succeeded));
        Assert.Equal(30, singleResults.Count(r => !r.Succeeded && r.ErrorCode == BudgetExhaustedCode && r.FailedPromotionId == promoCapId));
        Assert.Equal(100_000L, await fixture.QuerySingleAsync<long>(
            "SELECT spent_budget_minor_units FROM pricing.promotions WHERE id = @Id;",
            new { Id = promoCapId },
            ct));

        // Multi-promotion opposite-order contention: canonical lock order prevents deadlocks and savepoint rolls back partial spend.
        Guid promoWide = await fixture.SeedPromotionAsync(storeId, "Wide Budget", 500_000, starts, ends, ct);
        Guid promoTight = await fixture.SeedPromotionAsync(storeId, "Tight Budget", 10_000, starts, ends, ct);

        ReservePromotionBudgetsResultDto[] multiResults = await PricingIntegrationFixture.RunConcurrentAsync(
            20,
            i => ReserveBudgetInNewScopeAsync(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                i % 2 == 0
                    ? [new(promoWide, 10_000, "EGP"), new(promoTight, 10_000, "EGP")]
                    : [new(promoTight, 10_000, "EGP"), new(promoWide, 10_000, "EGP")],
                ct),
            ct);

        Assert.Single(multiResults, static r => r.Succeeded);
        Assert.Equal(19, multiResults.Count(r => !r.Succeeded && r.ErrorCode == BudgetExhaustedCode && r.FailedPromotionId == promoTight));
        Assert.Equal(10_000L, await fixture.QuerySingleAsync<long>(
            "SELECT spent_budget_minor_units FROM pricing.promotions WHERE id = @Id;",
            new { Id = promoWide },
            ct));
        Assert.Equal(10_000L, await fixture.QuerySingleAsync<long>(
            "SELECT spent_budget_minor_units FROM pricing.promotions WHERE id = @Id;",
            new { Id = promoTight },
            ct));
    }

    [Fact]
    public async Task OnOrderCancelled_ConcurrentCheckoutAndCancelOverRabbitMq_RevertsCapAndBudgetIdempotently()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid storeId = Guid.CreateVersion7(PricingIntegrationFixture.BaseUtcNow);
        DateTimeOffset starts = PricingIntegrationFixture.BaseUtcNow.AddHours(-1);
        DateTimeOffset ends = PricingIntegrationFixture.BaseUtcNow.AddHours(12);
        Guid couponId = await fixture.SeedCouponAsync(storeId, "REVERT20", globalCap: 10, perUserLimit: 1, ct);
        Guid promoId = await fixture.SeedPromotionAsync(storeId, "Revert Promo", 50_000, starts, ends, ct);

        // Wave 1: 5 orders consume 100% of the 50,000 budget (10,000 each) and 5 coupon redemptions.
        (Guid OrderGroupId, Guid BuyerId)[] wave1 = [.. Enumerable.Range(0, 5).Select(_ => (Guid.CreateVersion7(), Guid.CreateVersion7()))];
        await PricingIntegrationFixture.RunConcurrentAsync(
            wave1.Length,
            async i =>
            {
                RedeemCouponResultDto couponRes = await RedeemCouponInNewScopeAsync(couponId, wave1[i].BuyerId, wave1[i].OrderGroupId, ct);
                ReservePromotionBudgetsResultDto promoRes = await ReserveBudgetInNewScopeAsync(
                    wave1[i].OrderGroupId,
                    wave1[i].BuyerId,
                    [new(promoId, 10_000, "EGP")],
                    ct);
                Assert.True(couponRes.Succeeded && promoRes.Succeeded);
                return true;
            },
            ct);

        Assert.Equal(5, await fixture.QuerySingleAsync<int>("SELECT used_count FROM pricing.coupons WHERE id = @Id;", new { Id = couponId }, ct));
        Assert.Equal(50_000L, await fixture.QuerySingleAsync<long>("SELECT spent_budget_minor_units FROM pricing.promotions WHERE id = @Id;", new { Id = promoId }, ct));

        // Wave 2: Concurrently cancel 3 wave-1 orders over RabbitMQ (plus 1 duplicate EventId) while 6 new buyers contend for freed budget.
        OrderCancelledIntegrationEvent[] cancelEvents =
        [
            .. Enumerable.Range(0, 3).Select(i => new OrderCancelledIntegrationEvent(
                EventId: Guid.CreateVersion7(),
                OccurredAt: fixture.Clock.GetUtcNow(),
                SubOrderId: Guid.CreateVersion7(),
                OrderGroupId: wave1[i].OrderGroupId,
                BuyerId: wave1[i].BuyerId,
                StoreId: storeId,
                RefundableMinorUnits: 50_000,
                CurrencyCode: "EGP",
                Reason: "Buyer cancelled checkout")),
        ];

        Task publishCancelsTask = Task.WhenAll(
            fixture.PublishOrderCancelledAsync(cancelEvents[0], ct),
            fixture.PublishOrderCancelledAsync(cancelEvents[1], ct),
            fixture.PublishOrderCancelledAsync(cancelEvents[2], ct),
            fixture.PublishOrderCancelledAsync(cancelEvents[0], ct)); // duplicate delivery tests inbox deduplication

        Task<ReservePromotionBudgetsResultDto[]> wave2Task = PricingIntegrationFixture.RunConcurrentAsync(
            6,
            _ => ReserveBudgetInNewScopeAsync(Guid.CreateVersion7(), Guid.CreateVersion7(), [new(promoId, 10_000, "EGP")], ct),
            ct);

        await Task.WhenAll(publishCancelsTask, wave2Task);
        ReservePromotionBudgetsResultDto[] wave2Results = await wave2Task;
        foreach (OrderCancelledIntegrationEvent cancelEvent in cancelEvents)
        {
            await fixture.WaitForPricingInboxProcessedAsync(cancelEvent.EventId, TimeSpan.FromSeconds(15), ct);
        }

        int wave2Winners = wave2Results.Count(static r => r.Succeeded);
        long finalSpent = await fixture.QuerySingleAsync<long>(
            "SELECT spent_budget_minor_units FROM pricing.promotions WHERE id = @Id;",
            new { Id = promoId },
            ct);

        Assert.InRange(wave2Winners, 0, 3);
        Assert.True(finalSpent <= 50_000L);
        Assert.Equal((2L + wave2Winners) * 10_000L, finalSpent);
        Assert.Equal(2, await fixture.QuerySingleAsync<int>(
            "SELECT used_count FROM pricing.coupons WHERE id = @Id;",
            new { Id = couponId },
            ct));
        Assert.Equal(3, await fixture.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM pricing.outbox_messages WHERE type = @Type;",
            new { Type = PricingEventTypes.CouponRedemptionReverted },
            ct));

        // Cancelled buyer can re-redeem now that per-user usage was cleanly decremented.
        RedeemCouponResultDto reRedeem = await RedeemCouponInNewScopeAsync(couponId, wave1[0].BuyerId, Guid.CreateVersion7(), ct);
        Assert.True(reRedeem.Succeeded);
        Assert.Equal(3, reRedeem.UsedCountAfter);
    }

    [Fact]
    public async Task ExpirePromotionsJob_ConcurrentReplicasAfterEndDate_DeactivatesOnceAndPublishesToRabbitMq()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid storeId = Guid.CreateVersion7(PricingIntegrationFixture.BaseUtcNow);
        DateTimeOffset starts = PricingIntegrationFixture.BaseUtcNow.AddHours(-1);
        DateTimeOffset expireAt = PricingIntegrationFixture.BaseUtcNow.AddHours(1);

        Guid[] expiringIds = new Guid[8];
        for (int i = 0; i < expiringIds.Length; i++)
        {
            expiringIds[i] = await fixture.SeedPromotionAsync(
                storeId,
                $"Expiring Promo {i}",
                100_000,
                starts,
                expireAt,
                ct,
                targetSkuIds: [Guid.CreateVersion7()]);
        }

        Guid futurePromoId = await fixture.SeedPromotionAsync(
            storeId,
            "Future Promo",
            100_000,
            starts,
            PricingIntegrationFixture.BaseUtcNow.AddHours(2),
            ct);

        fixture.Clock.Advance(TimeSpan.FromMinutes(59) + TimeSpan.FromSeconds(59));
        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            ExpirePromotionsJobResult early = await scope.ServiceProvider.GetRequiredService<ExpirePromotionsJob>().ExecuteAsync(ct);
            Assert.Equal(0, early.TotalExpired);
        }

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        ExpirePromotionsOptions smallBatch = new() { BatchSize = 3, MaxBatchesPerRun = 20 };
        ExpirePromotionsJobResult[] replicaResults = await PricingIntegrationFixture.RunConcurrentAsync(
            2,
            _ => new ExpirePromotionsJob(fixture.ScopeFactory, smallBatch, NullLogger<ExpirePromotionsJob>.Instance).ExecuteAsync(ct),
            ct);

        Assert.Equal(8, replicaResults.Sum(static r => r.TotalExpired));
        Assert.Equal(8, await fixture.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM pricing.promotions WHERE is_active = FALSE AND expired_at = @ExpiredAt;",
            new { ExpiredAt = expireAt.ToUniversalTime() },
            ct));
        Assert.True(await fixture.QuerySingleAsync<bool>(
            "SELECT is_active AND expired_at IS NULL FROM pricing.promotions WHERE id = @Id;",
            new { Id = futurePromoId },
            ct));
        Assert.Equal(8, await fixture.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM pricing.outbox_messages WHERE type = @Type;",
            new { Type = PricingEventTypes.PromotionExpired },
            ct));

        int published = await fixture.FlushPricingOutboxAsync(ct);
        Assert.Equal(8, published);

        await fixture.WaitForObservedEventsAsync(
            events => events.Count(e => e.EventType == PricingEventTypes.PromotionExpired) == 8,
            TimeSpan.FromSeconds(15),
            ct);

        Guid[] observedPromoIds =
        [
            .. fixture.ObservedEvents
                .Where(e => e.EventType == PricingEventTypes.PromotionExpired)
                .Select(e => JsonSerializer.Deserialize<PromotionExpiredIntegrationEvent>(e.PayloadJson, WebJsonOptions)!.PromotionId),
        ];
        Assert.Equal(expiringIds.OrderBy(static id => id), observedPromoIds.OrderBy(static id => id));
    }

    private async Task<RedeemCouponResultDto> RedeemCouponInNewScopeAsync(
        Guid couponId,
        Guid buyerId,
        Guid orderGroupId,
        CancellationToken ct)
    {
        await using AsyncServiceScope scope = fixture.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IPricingApi>()
            .RedeemCouponAsync(new RedeemCouponRequestDto(couponId, buyerId, orderGroupId, 2000, "EGP"), ct);
    }

    private async Task<ReservePromotionBudgetsResultDto> ReserveBudgetInNewScopeAsync(
        Guid orderGroupId,
        Guid buyerId,
        IReadOnlyList<PromotionBudgetLineDto> lines,
        CancellationToken ct)
    {
        await using AsyncServiceScope scope = fixture.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IPricingApi>()
            .ReservePromotionBudgetsAsync(new ReservePromotionBudgetsRequestDto(orderGroupId, buyerId, lines), ct);
    }
}
