using Microsoft.Extensions.DependencyInjection;

using Orbit.Modules.Vendors.Application.Tests.TestDoubles;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Domain.Applications;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.Tests.PublicApi;

public sealed class VendorsApiCacheTests
{
    [Fact]
    public async Task IsStoreActiveAsync_CachesWithinShortTtl_AndRefreshesAfterExpiry()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TimeSpan ttl = TimeSpan.FromSeconds(30);
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(
            storeActiveCacheTtl: ttl,
            cancellationToken: ct);

        Store store = Store.CreateFromApproval(
            VendorApplicationId.New(host.TimeProvider),
            Guid.CreateVersion7(),
            "owner@store.eg",
            "Delta Electronics",
            null,
            host.TimeProvider).Value;
        await host.Stores.AddAsync(store, ct);

        using IServiceScope scope = host.Services.CreateScope();
        IVendorsApi api = scope.ServiceProvider.GetRequiredService<IVendorsApi>();

        Assert.True(await api.IsStoreActiveAsync(store.Id.Value, ct));
        Assert.Equal(1, host.Stores.IsStoreActiveReadCount);

        // Suspend store in backing store while cache entry is still fresh.
        Assert.True(store.Suspend("Compliance review", host.TimeProvider).IsSuccess);
        host.TimeProvider.Advance(TimeSpan.FromSeconds(15));

        Assert.True(await api.IsStoreActiveAsync(store.Id.Value, ct));
        Assert.Equal(1, host.Stores.IsStoreActiveReadCount);

        // Advance past short TTL -> next read hits backing store and sees Suspended (false).
        host.TimeProvider.Advance(TimeSpan.FromSeconds(16));
        Assert.False(await api.IsStoreActiveAsync(store.Id.Value, ct));
        Assert.Equal(2, host.Stores.IsStoreActiveReadCount);

        // False result is also cached until TTL expires.
        Assert.False(await api.IsStoreActiveAsync(store.Id.Value, ct));
        Assert.Equal(2, host.Stores.IsStoreActiveReadCount);
    }

    [Fact]
    public async Task IsStoreActiveAsync_ExplicitInvalidation_ForcesImmediateRefresh()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(
            storeActiveCacheTtl: TimeSpan.FromSeconds(30),
            cancellationToken: ct);

        Store store = Store.CreateFromApproval(
            VendorApplicationId.New(host.TimeProvider),
            Guid.CreateVersion7(),
            "owner@fast.eg",
            "Fast Store",
            null,
            host.TimeProvider).Value;
        await host.Stores.AddAsync(store, ct);

        using IServiceScope scope = host.Services.CreateScope();
        IVendorsApi api = scope.ServiceProvider.GetRequiredService<IVendorsApi>();

        Assert.True(await api.IsStoreActiveAsync(store.Id.Value, ct));
        Assert.Equal(1, host.Stores.IsStoreActiveReadCount);

        Assert.True(store.Suspend("Fraud alert", host.TimeProvider).IsSuccess);
        host.StoreActiveCache.Invalidate(store.Id.Value);

        Assert.False(await api.IsStoreActiveAsync(store.Id.Value, ct));
        Assert.Equal(2, host.Stores.IsStoreActiveReadCount);
    }

    [Fact]
    public async Task GetStoreAsync_AndIsStoreMemberAsync_DelegateToReadRepository()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);
        Guid ownerId = Guid.CreateVersion7();
        Store store = Store.CreateFromApproval(
            VendorApplicationId.New(host.TimeProvider),
            ownerId,
            "owner@delegated.eg",
            "Delegated Store",
            "متجر",
            host.TimeProvider).Value;
        await host.Stores.AddAsync(store, ct);

        using IServiceScope scope = host.Services.CreateScope();
        IVendorsApi api = scope.ServiceProvider.GetRequiredService<IVendorsApi>();

        var dto = await api.GetStoreAsync(store.Id.Value, ct);
        Assert.NotNull(dto);
        Assert.Equal("Delegated Store", dto.Name);
        Assert.Equal("Active", dto.Status);

        Assert.True(await api.IsStoreMemberAsync(store.Id.Value, ownerId, ct));
        Assert.False(await api.IsStoreMemberAsync(store.Id.Value, Guid.CreateVersion7(), ct));
    }
}
