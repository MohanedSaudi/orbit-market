using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Application.PublicApi;
using Orbit.Modules.Inventory.Application.Reservations.ExpireReservations;
using Orbit.Modules.Inventory.Contracts;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Domain.FlashSales;
using Orbit.Modules.Inventory.Domain.Reservations;
using Orbit.Modules.Inventory.Domain.Returns;
using Orbit.Modules.Inventory.Domain.StockItems;
using Orbit.Modules.Inventory.Infrastructure.FlashSales;
using Orbit.Modules.Inventory.Infrastructure.Jobs;
using Orbit.Modules.Inventory.Infrastructure.Messaging;
using Orbit.Modules.Inventory.Infrastructure.Persistence;
using Orbit.Modules.Inventory.Infrastructure.Reservations;
using Orbit.Modules.Inventory.Infrastructure.Returns;
using Orbit.Modules.Inventory.Infrastructure.StockItems;

namespace Orbit.Modules.Inventory.Infrastructure;

public static class InventoryModule
{
    public const string ModuleName = "inventory";
    public const string SchemaName = InventoryDbContext.SchemaName;

    public static IServiceCollection AddInventoryModule(
        this IServiceCollection services,
        string connectionString,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _ = configuration;

        services.TryAddSingleton(TimeProvider.System);

        services.AddDbContext<InventoryDbContext>(options =>
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", InventoryDbContext.SchemaName)));

        services.TryAddSingleton<IDbConnectionFactory>(_ =>
            new NpgsqlConnectionFactory(NpgsqlDataSource.Create(connectionString), ownsDataSources: true));

        services.AddScoped<InventoryUnitOfWork>();
        services.AddScoped<IInventoryUnitOfWork>(sp => sp.GetRequiredService<InventoryUnitOfWork>());
        services.AddModuleUnitOfWork<IInventoryUnitOfWork, IInventoryUnitOfWork>();

        services.AddScoped<IWarehouseRepository, WarehouseRepository>();
        services.AddScoped<IStockItemRepository, StockItemRepository>();
        services.AddScoped<IStockItemReadRepository, DapperStockItemReadRepository>();
        services.AddScoped<IReservationRepository, ReservationRepository>();
        services.AddScoped<IReservationReadRepository, DapperReservationReadRepository>();
        services.AddScoped<IFlashSaleRuleRepository, FlashSaleRuleRepository>();
        services.AddScoped<IFlashSaleReadRepository, DapperFlashSaleReadRepository>();
        services.AddScoped<IReturnInspectionRepository, ReturnInspectionRepository>();
        services.AddScoped<IDamagedStockReadRepository, DapperDamagedStockReadRepository>();
        services.AddScoped<IBucketAllocatorSqlSession, EfCoreBucketAllocatorSqlSession>();
        services.AddScoped<IBucketAllocator, BucketAllocator>();
        services.AddScoped<IAtomicStockSqlSession, EfCoreAtomicStockSqlSession>();
        services.AddScoped<IAtomicStockUpdater, AtomicStockUpdater>();
        services.AddScoped<IExpiredReservationSqlSession, EfCoreExpiredReservationSqlSession>();
        services.AddScoped<IExpiredReservationBatchClaimer, PostgresExpiredReservationBatchClaimer>();
        services.TryAddSingleton(new ExpireReservationsOptions());
        services.AddTransient<ExpireReservationsJob>();
        services.AddScoped<IInventoryOutbox, InventoryOutbox>();
        services.AddScoped<IInventoryApi, InventoryApi>();

        services.AddInventoryConsumers();

        services.AddOrbitDispatcher(options =>
            options.RegisterServicesFromAssemblyContaining<IInventoryUnitOfWork>());

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterInventoryIntegrationEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<StockAdjustedIntegrationEvent>(InventoryEventTypes.StockAdjusted, version: 1);
        registry.Register<StockReservedIntegrationEvent>(InventoryEventTypes.StockReserved, version: 1);
        registry.Register<StockReservationFailedIntegrationEvent>(InventoryEventTypes.StockReservationFailed, version: 1);
        registry.Register<ReservationCommittedIntegrationEvent>(InventoryEventTypes.ReservationCommitted, version: 1);
        registry.Register<ReservationReleasedIntegrationEvent>(InventoryEventTypes.ReservationReleased, version: 1);
        registry.Register<ReservationExpiredIntegrationEvent>(InventoryEventTypes.ReservationExpired, version: 1);
        registry.Register<StockLowIntegrationEvent>(InventoryEventTypes.StockLow, version: 1);
        registry.Register<ItemRestockedIntegrationEvent>(InventoryEventTypes.ItemRestocked, version: 1);
        registry.Register<ItemMarkedDamagedIntegrationEvent>(InventoryEventTypes.ItemMarkedDamaged, version: 1);
        registry.RegisterInventoryConsumedEvents();

        return registry;
    }
}
