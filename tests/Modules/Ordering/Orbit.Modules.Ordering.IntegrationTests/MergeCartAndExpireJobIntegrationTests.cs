using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Carts;
using Orbit.Modules.Ordering.Application.Carts.AddCartItem;
using Orbit.Modules.Ordering.Application.Carts.GetCart;
using Orbit.Modules.Ordering.Application.Carts.MergeCart;
using Orbit.Modules.Ordering.Infrastructure.Jobs;
using Orbit.Modules.Ordering.IntegrationTests.Fixtures;

namespace Orbit.Modules.Ordering.IntegrationTests;

[Collection(OrderingIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class MergeCartAndExpireJobIntegrationTests(OrderingIntegrationFixture fixture)
{
    [Fact]
    public async Task MergeCart_PersistsWithoutDuplicates_RefreshesPrices_AndGetCartViaDapperMatches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid sharedSku = Guid.CreateVersion7();
        Guid guestOnlySku = Guid.CreateVersion7();
        const string guestToken = "pg-guest-cookie-token-01";

        fixture.PricingApi.SetPrice(sharedSku, storeId, 10_000, "EGP");
        fixture.PricingApi.SetPrice(guestOnlySku, storeId, 15_000, "EGP");

        Guid guestCartId;
        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

            Result<CartResponse> g1 = await dispatcher.SendAsync(
                new AddCartItemCommand(null, guestToken, sharedSku, storeId, 2), ct);
            Assert.True(g1.IsSuccess);
            guestCartId = g1.Value.CartId!.Value;

            Result<CartResponse> g2 = await dispatcher.SendAsync(
                new AddCartItemCommand(null, guestToken, guestOnlySku, storeId, 1), ct);
            Assert.True(g2.IsSuccess);

            Result<CartResponse> b1 = await dispatcher.SendAsync(
                new AddCartItemCommand(buyerId, null, sharedSku, storeId, 3), ct);
            Assert.True(b1.IsSuccess);
        }

        // Update prices before merge to verify IPricingApi refresh
        fixture.PricingApi.SetPrice(sharedSku, storeId, 12_000, "EGP");
        fixture.PricingApi.SetPrice(guestOnlySku, storeId, 14_000, "EGP");

        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            Result<CartResponse> merged = await dispatcher.SendAsync(
                new MergeCartCommand(buyerId, guestToken), ct);

            Assert.True(merged.IsSuccess);
            Assert.Equal(2, merged.Value.Items.Count);
            Assert.Equal(5, merged.Value.Items.Single(i => i.SkuId == sharedSku).Quantity);
            Assert.Equal(12_000, merged.Value.Items.Single(i => i.SkuId == sharedSku).UnitPriceMinorUnits);
            Assert.Equal(1, merged.Value.Items.Single(i => i.SkuId == guestOnlySku).Quantity);
            Assert.Equal(14_000, merged.Value.Items.Single(i => i.SkuId == guestOnlySku).UnitPriceMinorUnits);
            Assert.Equal(74_000, merged.Value.SubtotalMinorUnits);
        }

        // Guest cart persisted as Merged
        Assert.Equal("Merged", await fixture.GetCartStatusAsync(guestCartId, ct));

        // Dapper GetCart query reads persisted merged cart from ordering schema
        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            Result<CartResponse> fetched = await dispatcher.SendAsync(new GetCartQuery(buyerId, null), ct);

            Assert.True(fetched.IsSuccess);
            Assert.False(fetched.Value.IsGuest);
            Assert.Equal(2, fetched.Value.Items.Count);
            Assert.Equal(74_000, fetched.Value.SubtotalMinorUnits);
        }
    }

    [Fact]
    public async Task ExpireCartsJob_ExpiresStaleCartsInPostgres_UsingTimeProviderAndSkipLocked()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid skuId = Guid.CreateVersion7();
        const string guestToken = "pg-expiring-guest-01";
        fixture.PricingApi.SetPrice(skuId, storeId, 5_000, "EGP");

        Guid guestCartId;
        Guid buyerCartId;
        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            guestCartId = (await dispatcher.SendAsync(
                new AddCartItemCommand(null, guestToken, skuId, storeId, 1), ct)).Value.CartId!.Value;
            buyerCartId = (await dispatcher.SendAsync(
                new AddCartItemCommand(buyerId, null, skuId, storeId, 1), ct)).Value.CartId!.Value;
        }

        ExpireCartsJob job = fixture.Services.GetRequiredService<ExpireCartsJob>();

        // Before expiry: 0 expired
        ExpireCartsJobResult beforeExpiry = await job.ExecuteAsync(ct);
        Assert.Equal(0, beforeExpiry.TotalExpired);

        // Advance 8 days -> guest cart (7d TTL) expires; buyer cart (30d TTL) stays active
        fixture.Clock.Advance(TimeSpan.FromDays(8));
        ExpireCartsJobResult afterGuestTtl = await job.ExecuteAsync(ct);
        Assert.Equal(1, afterGuestTtl.TotalExpired);
        Assert.Equal("Expired", await fixture.GetCartStatusAsync(guestCartId, ct));
        Assert.Equal("Active", await fixture.GetCartStatusAsync(buyerCartId, ct));

        // Re-running immediately is idempotent
        ExpireCartsJobResult replay = await job.ExecuteAsync(ct);
        Assert.Equal(0, replay.TotalExpired);

        // Advance 23 more days (31 total) -> buyer cart expires too
        fixture.Clock.Advance(TimeSpan.FromDays(23));
        ExpireCartsJobResult afterBuyerTtl = await job.ExecuteAsync(ct);
        Assert.Equal(1, afterBuyerTtl.TotalExpired);
        Assert.Equal("Expired", await fixture.GetCartStatusAsync(buyerCartId, ct));
    }
}
