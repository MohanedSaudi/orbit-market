using Orbit.Modules.Identity.Infrastructure.Redis;

using StackExchange.Redis;

using Testcontainers.Redis;

namespace Orbit.Modules.Identity.Application.Tests.Sessions;

public sealed class SessionRevocationStoreTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task SessionRevocationStore_AndNotBeforeStore_RoundTripWithRealRedis()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using RedisContainer container = new RedisBuilder("redis:7.4-alpine").Build();
        await container.StartAsync(ct);

        await using ConnectionMultiplexer multiplexer = await ConnectionMultiplexer.ConnectAsync(container.GetConnectionString());
        SessionRevocationStore sidStore = new(multiplexer);
        NotBeforeStore nbfStore = new(multiplexer);

        await sidStore.RevokeSessionAsync("kc-sid-int-1", TimeSpan.FromMinutes(10), ct);
        Assert.True(await sidStore.IsSessionRevokedAsync("kc-sid-int-1", ct));
        Assert.False(await sidStore.IsSessionRevokedAsync("kc-sid-int-missing", ct));

        IDatabase db = multiplexer.GetDatabase();
        RedisValue rawSid = await db.StringGetAsync($"{SessionRevocationStore.KeyPrefix}:kc-sid-int-1");
        Assert.Equal("1", rawSid.ToString());
        TimeSpan? ttl = await db.KeyTimeToLiveAsync($"{SessionRevocationStore.KeyPrefix}:kc-sid-int-1");
        Assert.NotNull(ttl);
        Assert.True(ttl.Value > TimeSpan.FromMinutes(9));

        DateTimeOffset nbf = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        await nbfStore.SetNotBeforeAsync("kc-sub-int-1", nbf, TimeSpan.FromHours(12), ct);
        DateTimeOffset? loadedNbf = await nbfStore.GetNotBeforeAsync("kc-sub-int-1", ct);
        Assert.Equal(nbf, loadedNbf);
    }
}
