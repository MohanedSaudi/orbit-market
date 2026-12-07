using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using Orbit.Modules.Pricing.Contracts;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.IntegrationTests.Fixtures;

namespace Orbit.Modules.Pricing.IntegrationTests;

[Collection(PricingIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class CouponCapConcurrencyTests(PricingIntegrationFixture fixture)
{
    private const string ExhaustedErrorCode = "Pricing.Coupon.Exhausted";
    private const string PerUserLimitErrorCode = "Pricing.Coupon.PerUserLimitReached";
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task RedeemCoupon_2000ConcurrentDistinctBuyersOnCap1000_AllowsExactly1000AndStagesExhaustedOnce()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid storeId = Guid.CreateVersion7(PricingIntegrationFixture.BaseUtcNow);
        Guid couponId = await fixture.SeedCouponAsync(storeId, "FLASH1000", globalCap: 1000, perUserLimit: 1, ct);

        RedeemCouponResultDto[] results = await PricingIntegrationFixture.RunConcurrentAsync(
            2000,
            _ => RedeemInNewScopeAsync(couponId, Guid.CreateVersion7(), Guid.CreateVersion7(), ct),
            ct);

        RedeemCouponResultDto[] winners = [.. results.Where(static r => r.Succeeded)];
        RedeemCouponResultDto[] losers = [.. results.Where(static r => !r.Succeeded)];

        Assert.Equal(1000, winners.Length);
        Assert.Equal(1000, losers.Length);
        Assert.Equal(1000, winners.Select(static r => r.UsedCountAfter).Distinct().Count());
        Assert.Equal(1, winners.Min(static r => r.UsedCountAfter));
        Assert.Equal(1000, winners.Max(static r => r.UsedCountAfter));

        RedeemCouponResultDto exhaustingWinner = Assert.Single(winners, static r => r.Exhausted);
        Assert.Equal(1000, exhaustingWinner.UsedCountAfter);

        Assert.All(losers, r =>
        {
            Assert.True(r.Exhausted);
            Assert.Equal(ExhaustedErrorCode, r.ErrorCode);
            Assert.Null(r.RedemptionId);
        });

        Assert.Equal(1000, await fixture.QuerySingleAsync<int>(
            "SELECT used_count FROM pricing.coupons WHERE id = @CouponId;",
            new { CouponId = couponId },
            ct));
        Assert.Equal(1000, await fixture.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM pricing.coupon_redemptions WHERE coupon_id = @CouponId AND status = 'Redeemed';",
            new { CouponId = couponId },
            ct));
        Assert.Equal(1000, await fixture.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM pricing.coupon_user_usages WHERE coupon_id = @CouponId AND used_count = 1;",
            new { CouponId = couponId },
            ct));
        Assert.Equal(1, await fixture.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM pricing.outbox_messages WHERE type = @Type AND aggregate_id = @Id;",
            new { Type = PricingEventTypes.CouponExhausted, Id = couponId.ToString("D") },
            ct));
        Assert.Equal(1000, await fixture.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM pricing.outbox_messages WHERE type = @Type;",
            new { Type = PricingEventTypes.CouponRedeemed },
            ct));

        int published = await fixture.FlushPricingOutboxAsync(ct);
        Assert.Equal(1001, published);

        await fixture.WaitForObservedEventsAsync(
            events => events.Any(e => e.EventType == PricingEventTypes.CouponExhausted && e.AggregateId == couponId.ToString("D")),
            TimeSpan.FromSeconds(15),
            ct);

        ObservedPricingEvent exhaustedObserved = Assert.Single(
            fixture.ObservedEvents,
            e => e.EventType == PricingEventTypes.CouponExhausted && e.AggregateId == couponId.ToString("D"));
        CouponExhaustedIntegrationEvent? payload = JsonSerializer.Deserialize<CouponExhaustedIntegrationEvent>(
            exhaustedObserved.PayloadJson,
            WebJsonOptions);
        Assert.NotNull(payload);
        Assert.Equal((couponId, 1000, 1000), (payload.CouponId, payload.GlobalCap, payload.UsedCount));
    }

    [Fact]
    public async Task RedeemCoupon_50ConcurrentSameBuyerOnPerUserLimit1_AllowsExactly1AndRejects49()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid storeId = Guid.CreateVersion7(PricingIntegrationFixture.BaseUtcNow);
        Guid couponId = await fixture.SeedCouponAsync(storeId, "ONCEPERBUYER", globalCap: 100, perUserLimit: 1, ct);
        Guid buyerId = Guid.CreateVersion7();

        RedeemCouponResultDto[] results = await PricingIntegrationFixture.RunConcurrentAsync(
            50,
            _ => RedeemInNewScopeAsync(couponId, buyerId, Guid.CreateVersion7(), ct),
            ct);

        RedeemCouponResultDto winner = Assert.Single(results, static r => r.Succeeded);
        RedeemCouponResultDto[] losers = [.. results.Where(static r => !r.Succeeded)];

        Assert.Equal(1, winner.UsedCountAfter);
        Assert.Equal(49, losers.Length);
        Assert.All(losers, r =>
        {
            Assert.False(r.Exhausted);
            Assert.Equal(PerUserLimitErrorCode, r.ErrorCode);
        });

        Assert.Equal(1, await fixture.QuerySingleAsync<int>(
            "SELECT used_count FROM pricing.coupons WHERE id = @CouponId;",
            new { CouponId = couponId },
            ct));
        Assert.Equal(1, await fixture.QuerySingleAsync<int>(
            "SELECT used_count FROM pricing.coupon_user_usages WHERE coupon_id = @CouponId AND buyer_id = @BuyerId;",
            new { CouponId = couponId, BuyerId = buyerId },
            ct));
    }

    private async Task<RedeemCouponResultDto> RedeemInNewScopeAsync(
        Guid couponId,
        Guid buyerId,
        Guid orderGroupId,
        CancellationToken ct)
    {
        await using AsyncServiceScope scope = fixture.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IPricingApi>()
            .RedeemCouponAsync(new RedeemCouponRequestDto(couponId, buyerId, orderGroupId, 2000, "EGP"), ct);
    }
}
