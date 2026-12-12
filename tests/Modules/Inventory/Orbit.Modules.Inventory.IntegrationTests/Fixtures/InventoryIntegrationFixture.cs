using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Inventory.Contracts;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Inventory.Infrastructure;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;

using Testcontainers.PostgreSql;

namespace Orbit.Modules.Inventory.IntegrationTests.Fixtures;

[CollectionDefinition(Name)]
public sealed class InventoryIntegrationSuite : ICollectionFixture<InventoryIntegrationFixture>
{
    public const string Name = "Inventory PostgreSQL Concurrency";
}

public sealed class MutableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
{
    private long _utcTicks = initialUtcNow.UtcTicks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

    public void SetUtcNow(DateTimeOffset utcNow) => Interlocked.Exchange(ref _utcTicks, utcNow.UtcTicks);

    public void Advance(TimeSpan delta) => Interlocked.Add(ref _utcTicks, delta.Ticks);
}

public sealed class InventoryIntegrationFixture : IAsyncLifetime
{
    public static readonly DateTimeOffset BaseUtcNow = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18-alpine")
        .WithDatabase("orbit_inventory_test")
        .WithUsername("orbit_admin")
        .WithPassword("orbit_admin_pass")
        .WithCommand("-c", "max_connections=250")
        .Build();

    private ServiceProvider? _serviceProvider;
    private NpgsqlDataSource? _dataSource;

    public MutableTimeProvider Clock { get; } = new(BaseUtcNow);

    public IServiceScopeFactory ScopeFactory => _serviceProvider!.GetRequiredService<IServiceScopeFactory>();

    public async ValueTask InitializeAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await _postgres.StartAsync(ct).ConfigureAwait(false);

        string cs = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { MaxPoolSize = 150, Timeout = 30 }.ConnectionString;
        _dataSource = NpgsqlDataSource.Create(cs);

        ServiceCollection services = new();
        services.AddSingleton<TimeProvider>(Clock);
        services.AddSingleton<IVendorsApi>(new StubVendorsApi());
        services.AddOrbitPersistence();
        services.AddInventoryModule(cs);
        _serviceProvider = services.BuildServiceProvider();

        Type dbContextType = typeof(InventoryModule).Assembly.GetType(
            "Orbit.Modules.Inventory.Infrastructure.Persistence.InventoryDbContext", throwOnError: true)!;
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
        await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(
            "TRUNCATE TABLE inventory.flash_sale_buckets, inventory.flash_sale_buyer_usages, inventory.flash_sale_rules, inventory.reservation_lines, inventory.reservations, inventory.stock_adjustments, inventory.stock_items, inventory.warehouses, inventory.outbox_messages, inventory.inbox_messages;",
            cancellationToken: ct)).ConfigureAwait(false);
    }

    public async Task<Guid> SeedStockItemAsync(Guid storeId, Guid skuId, int onHand, CancellationToken ct)
    {
        DateTimeOffset now = Clock.GetUtcNow();
        await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        Guid warehouseId = await conn.QuerySingleAsync<Guid>(new CommandDefinition(
            "INSERT INTO inventory.warehouses (id, store_id, code, name, is_default, is_active, created_at) VALUES (@Id, @StoreId, 'DEFAULT', 'Default Warehouse', TRUE, TRUE, @Now) ON CONFLICT (store_id, code) DO UPDATE SET is_active = EXCLUDED.is_active RETURNING id;",
            new { Id = Guid.CreateVersion7(now), StoreId = storeId, Now = now },
            cancellationToken: ct)).ConfigureAwait(false);

        Guid stockItemId = Guid.CreateVersion7(now);
        await conn.ExecuteAsync(new CommandDefinition(
            "INSERT INTO inventory.stock_items (id, store_id, sku_id, warehouse_id, sku_code, on_hand, reserved, low_stock_threshold, is_active, created_at, updated_at) VALUES (@Id, @StoreId, @SkuId, @WarehouseId, @SkuCode, @OnHand, 0, 0, TRUE, @Now, @Now);",
            new { Id = stockItemId, StoreId = storeId, SkuId = skuId, WarehouseId = warehouseId, SkuCode = $"SKU-{skuId:N}"[..16], OnHand = onHand, Now = now },
            cancellationToken: ct)).ConfigureAwait(false);

        return stockItemId;
    }

    public async Task<StockItemDto> GetRequiredStockAsync(Guid skuId, CancellationToken ct)
    {
        await using AsyncServiceScope scope = CreateScope();
        StockItemDto? stock = await scope.ServiceProvider.GetRequiredService<IInventoryApi>().GetStockAsync(skuId, ct).ConfigureAwait(false);
        Assert.NotNull(stock);
        return stock;
    }

    public async Task<int> QueryCountAsync(string sql, object? param, CancellationToken ct)
    {
        await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        return await conn.QuerySingleAsync<int>(new CommandDefinition(sql, param, cancellationToken: ct)).ConfigureAwait(false);
    }

    private sealed class StubVendorsApi : IVendorsApi
    {
        public Task<StoreDto?> GetStoreAsync(Guid storeId, CancellationToken cancellationToken) =>
            Task.FromResult<StoreDto?>(null);

        public Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }
}
