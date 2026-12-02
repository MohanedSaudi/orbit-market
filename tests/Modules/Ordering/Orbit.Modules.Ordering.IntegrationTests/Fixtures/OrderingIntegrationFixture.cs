using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ordering.Infrastructure;
using Orbit.Modules.Pricing.Contracts;
using Orbit.Modules.Pricing.Contracts.Dtos;

using Testcontainers.PostgreSql;

namespace Orbit.Modules.Ordering.IntegrationTests.Fixtures;

[CollectionDefinition(Name)]
public sealed class OrderingIntegrationSuite : ICollectionFixture<OrderingIntegrationFixture>
{
    public const string Name = "Ordering PostgreSQL Integration";
}

public sealed class MutableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
{
    private long _utcTicks = initialUtcNow.UtcTicks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

    public void SetUtcNow(DateTimeOffset utcNow) => Interlocked.Exchange(ref _utcTicks, utcNow.UtcTicks);

    public void Advance(TimeSpan delta) => Interlocked.Add(ref _utcTicks, delta.Ticks);
}

public sealed class ControllablePricingApi : IPricingApi
{
    private readonly Dictionary<Guid, SkuPriceDto> _prices = [];

    public int GetSkuPricesCallCount { get; private set; }

    public void Reset()
    {
        _prices.Clear();
        GetSkuPricesCallCount = 0;
    }

    public void SetPrice(Guid skuId, Guid storeId, long unitPriceMinorUnits, string currencyCode = "EGP")
    {
        _prices[skuId] = new SkuPriceDto(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            storeId,
            skuId,
            $"SKU-{skuId:N}"[..12],
            unitPriceMinorUnits,
            currencyCode,
            0.14m,
            IsPriced: true,
            DateTimeOffset.UnixEpoch);
    }

    public Task<PriceCartResultDto> PriceCartAsync(PriceCartRequestDto request, CancellationToken cancellationToken) =>
        Task.FromResult(new PriceCartResultDto(false, null, "NotConfigured", "Not configured.", null));

    public Task<SkuPriceDto?> GetSkuPriceAsync(Guid skuId, CancellationToken cancellationToken) =>
        Task.FromResult(_prices.GetValueOrDefault(skuId));

    public Task<IReadOnlyList<SkuPriceDto>> GetSkuPricesAsync(
        IReadOnlyCollection<Guid> skuIds,
        CancellationToken cancellationToken)
    {
        GetSkuPricesCallCount++;
        IReadOnlyList<SkuPriceDto> list =
        [
            .. skuIds
                .Distinct()
                .Where(_prices.ContainsKey)
                .Select(id => _prices[id]),
        ];
        return Task.FromResult(list);
    }
}

public sealed class OrderingIntegrationFixture : IAsyncLifetime
{
    public static readonly DateTimeOffset BaseUtcNow = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18-alpine")
        .WithDatabase("orbit_ordering_test")
        .WithUsername("orbit_admin")
        .WithPassword("orbit_admin_pass")
        .Build();

    private ServiceProvider? _serviceProvider;
    private NpgsqlDataSource? _dataSource;

    public MutableTimeProvider Clock { get; } = new(BaseUtcNow);

    public ControllablePricingApi PricingApi { get; } = new();

    public IServiceProvider Services => _serviceProvider!;

    public async ValueTask InitializeAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await _postgres.StartAsync(ct).ConfigureAwait(false);

        string cs = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString())
        {
            MaxPoolSize = 50,
            Timeout = 30,
        }.ConnectionString;
        _dataSource = NpgsqlDataSource.Create(cs);

        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(Clock);
        services.AddSingleton<IPricingApi>(PricingApi);
        services.AddOrbitPersistence();
        services.AddOrderingModule(cs);
        _serviceProvider = services.BuildServiceProvider();

        Type dbContextType = typeof(OrderingModule).Assembly.GetType(
            "Orbit.Modules.Ordering.Infrastructure.Persistence.OrderingDbContext", throwOnError: true)!;
        await using AsyncServiceScope scope = _serviceProvider.CreateAsyncScope();
        await ((DbContext)scope.ServiceProvider.GetRequiredService(dbContextType)).Database.MigrateAsync(ct).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_serviceProvider is not null)
        {
            await _serviceProvider.DisposeAsync().ConfigureAwait(false);
        }

        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    public AsyncServiceScope CreateScope() => _serviceProvider!.CreateAsyncScope();

    public async Task ResetDatabaseAsync(CancellationToken ct)
    {
        Clock.SetUtcNow(BaseUtcNow);
        PricingApi.Reset();
        await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(
            "TRUNCATE TABLE ordering.cart_items, ordering.carts, ordering.order_lines, ordering.sub_orders, ordering.order_groups, ordering.outbox_messages, ordering.inbox_messages;",
            cancellationToken: ct)).ConfigureAwait(false);
    }

    public async Task<string?> GetCartStatusAsync(Guid cartId, CancellationToken ct)
    {
        await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        return await conn.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT status FROM ordering.carts WHERE id = @CartId;",
            new { CartId = cartId },
            cancellationToken: ct)).ConfigureAwait(false);
    }
}
