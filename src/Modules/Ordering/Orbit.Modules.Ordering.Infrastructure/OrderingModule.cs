using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Idempotency;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ordering.Application.Abstractions;
using Orbit.Modules.Ordering.Application.Carts.ExpireCarts;
using Orbit.Modules.Ordering.Application.Carts.GetCart;
using Orbit.Modules.Ordering.Application.Checkout;
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Application.Orders.CloseReturnWindows;
using Orbit.Modules.Ordering.Application.PublicApi;
using Orbit.Modules.Ordering.Application.Returns;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Domain.Returns;
using Orbit.Modules.Ordering.Infrastructure.Carts;
using Orbit.Modules.Ordering.Infrastructure.Checkout;
using Orbit.Modules.Ordering.Infrastructure.Gateways;
using Orbit.Modules.Ordering.Infrastructure.Jobs;
using Orbit.Modules.Ordering.Infrastructure.Orders;
using Orbit.Modules.Ordering.Infrastructure.Persistence;
using Orbit.Modules.Ordering.Infrastructure.Returns;

namespace Orbit.Modules.Ordering.Infrastructure;

public static class OrderingModule
{
    public const string ModuleName = "ordering";
    public const string SchemaName = OrderingDbContext.SchemaName;

    public static IServiceCollection AddOrderingModule(
        this IServiceCollection services,
        string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.TryAddSingleton(TimeProvider.System);

        services.AddDbContext<OrderingDbContext>(options =>
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", OrderingDbContext.SchemaName)));

        services.TryAddSingleton<IDbConnectionFactory>(_ =>
            new NpgsqlConnectionFactory(NpgsqlDataSource.Create(connectionString), ownsDataSources: true));

        services.AddScoped<OrderingUnitOfWork>();
        services.AddScoped<IOrderingUnitOfWork>(sp => sp.GetRequiredService<OrderingUnitOfWork>());
        services.AddModuleUnitOfWork<IOrderingUnitOfWork, IOrderingUnitOfWork>();

        services.AddScoped<ICartRepository, CartRepository>();
        services.AddScoped<ICartReadRepository, DapperCartReadRepository>();
        services.AddScoped<IExpiredCartSqlSession, EfCoreExpiredCartSqlSession>();
        services.AddScoped<IExpiredCartBatchClaimer, PostgresExpiredCartBatchClaimer>();
        services.TryAddSingleton(new ExpireCartsOptions());
        services.AddTransient<ExpireCartsJob>();
        services.AddScoped<IReturnWindowSqlSession, EfCoreReturnWindowSqlSession>();
        services.AddScoped<IReturnWindowBatchClaimer, PostgresReturnWindowBatchClaimer>();
        services.TryAddSingleton(new CloseReturnWindowsOptions());
        services.AddTransient<CloseReturnWindowsJob>();
        services.AddScoped<IOrderGroupRepository, OrderGroupRepository>();
        services.AddScoped<ISubOrderRepository, SubOrderRepository>();
        services.AddScoped<IReturnRequestRepository, ReturnRequestRepository>();
        services.AddScoped<IReturnReadRepository, DapperReturnReadRepository>();
        services.AddScoped<IVendorStoreStatusRepository, VendorStoreStatusRepository>();
        services.AddScoped<IOrderReadRepository, DapperOrderReadRepository>();
        services.AddScoped<IOrderingOutbox, OrderingOutbox>();
        services.AddScoped<IOrderingApi, OrderingApi>();

        services.TryAddSingleton(new OrderingGatewayOptions());
        services.TryAddSingleton<GatewayResiliencePolicy>();
        services.AddScoped<IIdentityCheckoutGateway, IdentityGateway>();
        services.AddScoped<IPricingCheckoutGateway, PricingGateway>();
        services.AddScoped<IInventoryCheckoutGateway, InventoryGateway>();
        services.AddScoped<IPaymentsCheckoutGateway, PaymentsGateway>();
        services.AddScoped<IVendorsStoreGateway, VendorsGateway>();
        services.AddScoped<CheckoutSagaCompensation>();

        services.AddModulePostgresIdempotencyStore<IOrderingUnitOfWork>(
            SchemaName,
            sp => sp.GetRequiredService<IDbConnectionFactory>());

        services.AddOrbitDispatcher(options =>
            options.RegisterServicesFromAssemblyContaining<IOrderingUnitOfWork>());

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterOrderingIntegrationEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<CheckoutStartedIntegrationEvent>(OrderingEventTypes.CheckoutStarted, version: 1);
        registry.Register<OrderGroupPlacedIntegrationEvent>(OrderingEventTypes.OrderGroupPlaced, version: 1);
        registry.Register<OrderGroupRejectedIntegrationEvent>(OrderingEventTypes.OrderGroupRejected, version: 1);
        registry.Register<OrderConfirmedIntegrationEvent>(OrderingEventTypes.OrderConfirmed, version: 1);
        registry.Register<OrderPackedIntegrationEvent>(OrderingEventTypes.OrderPacked, version: 1);
        registry.Register<OrderShippedIntegrationEvent>(OrderingEventTypes.OrderShipped, version: 1);
        registry.Register<OrderDeliveredIntegrationEvent>(OrderingEventTypes.OrderDelivered, version: 1);
        registry.Register<OrderCancelledIntegrationEvent>(OrderingEventTypes.OrderCancelled, version: 1);
        registry.Register<LineCancelledIntegrationEvent>(OrderingEventTypes.LineCancelled, version: 1);
        registry.Register<ReturnRequestedIntegrationEvent>(OrderingEventTypes.ReturnRequested, version: 1);
        registry.Register<ReturnApprovedIntegrationEvent>(OrderingEventTypes.ReturnApproved, version: 1);
        registry.Register<ReturnRejectedIntegrationEvent>(OrderingEventTypes.ReturnRejected, version: 1);
        registry.Register<ReturnCompletedIntegrationEvent>(OrderingEventTypes.ReturnCompleted, version: 1);
        registry.Register<ReturnWindowClosedIntegrationEvent>(OrderingEventTypes.ReturnWindowClosed, version: 1);
        registry.Register<OrderCompletedIntegrationEvent>(OrderingEventTypes.OrderCompleted, version: 1);

        return registry;
    }
}
