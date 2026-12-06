using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using Npgsql;

using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Fulfillment.Application.Abstractions;
using Orbit.Modules.Fulfillment.Application.PublicApi;
using Orbit.Modules.Fulfillment.Contracts;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Fulfillment.Domain.Shipments;
using Orbit.Modules.Fulfillment.Infrastructure.Couriers;
using Orbit.Modules.Fulfillment.Infrastructure.Gateways;
using Orbit.Modules.Fulfillment.Infrastructure.Messaging;
using Orbit.Modules.Fulfillment.Infrastructure.Persistence;
using Orbit.Modules.Fulfillment.Infrastructure.Shipments;

namespace Orbit.Modules.Fulfillment.Infrastructure;

public static class FulfillmentModule
{
    public const string ModuleName = "fulfillment";
    public const string SchemaName = FulfillmentDbContext.SchemaName;

    public static IServiceCollection AddFulfillmentModule(
        this IServiceCollection services,
        string connectionString,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.TryAddSingleton(TimeProvider.System);

        if (configuration is not null)
        {
            services.Configure<FulfillmentOptions>(configuration.GetSection(FulfillmentOptions.SectionName));
        }
        else
        {
            services.AddOptions<FulfillmentOptions>();
        }

        services.AddDbContext<FulfillmentDbContext>(options =>
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", FulfillmentDbContext.SchemaName)));

        services.TryAddSingleton<IDbConnectionFactory>(_ =>
            new NpgsqlConnectionFactory(NpgsqlDataSource.Create(connectionString), ownsDataSources: true));

        services.AddScoped<FulfillmentUnitOfWork>();
        services.AddScoped<IFulfillmentUnitOfWork>(sp => sp.GetRequiredService<FulfillmentUnitOfWork>());
        services.AddModuleUnitOfWork<IFulfillmentUnitOfWork, IFulfillmentUnitOfWork>();

        services.AddScoped<IShipmentRepository, ShipmentRepository>();
        services.AddScoped<IPendingShipmentRepository, PendingShipmentRepository>();
        services.AddScoped<IShipmentReadRepository, DapperShipmentReadRepository>();
        services.AddScoped<ICourierWebhookInbox, CourierWebhookInbox>();
        services.AddScoped<IFulfillmentStoreAccessGateway, FulfillmentStoreAccessGateway>();
        services.AddScoped<IFulfillmentApi, FulfillmentApi>();

        services.AddSingleton<LabelPrinter>();
        services.AddSingleton<ManualCourierGateway>();
        services.AddHttpClient<BostaCourierGateway>(ConfigureCourierHttpClient);
        services.AddHttpClient<AramexCourierGateway>(ConfigureCourierHttpClient);
        services.AddTransient<ICourierGateway>(sp => sp.GetRequiredService<BostaCourierGateway>());
        services.AddTransient<ICourierGateway>(sp => sp.GetRequiredService<AramexCourierGateway>());
        services.AddTransient<ICourierGateway>(sp => sp.GetRequiredService<ManualCourierGateway>());
        services.AddScoped<ICourierGatewayFactory, CourierGatewayFactory>();
        services.AddSingleton<ICourierWebhookVerifier, CourierWebhookVerifier>();

        services.AddOpenTelemetry()
            .WithTracing(tracing => tracing.AddSource(FulfillmentApplicationTelemetry.SourceName))
            .WithMetrics(metrics => metrics.AddMeter(FulfillmentApplicationTelemetry.SourceName));

        services.AddFulfillmentConsumers();

        services.AddOrbitDispatcher(options =>
            options.RegisterServicesFromAssemblyContaining<IFulfillmentUnitOfWork>());

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterFulfillmentIntegrationEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<ShipmentCreatedIntegrationEvent>(FulfillmentEventTypes.ShipmentCreated, version: 1);
        registry.Register<ShipmentInTransitIntegrationEvent>(FulfillmentEventTypes.ShipmentInTransit, version: 1);
        registry.Register<ShipmentDeliveredIntegrationEvent>(FulfillmentEventTypes.ShipmentDelivered, version: 1);
        registry.Register<DeliveryFailedIntegrationEvent>(FulfillmentEventTypes.DeliveryFailed, version: 1);
        registry.Register<ReturnShipmentCreatedIntegrationEvent>(FulfillmentEventTypes.ReturnShipmentCreated, version: 1);
        registry.Register<ReturnReceivedIntegrationEvent>(FulfillmentEventTypes.ReturnReceived, version: 1);
        registry.RegisterFulfillmentConsumedEvents();

        return registry;
    }

    private static void ConfigureCourierHttpClient(IServiceProvider sp, HttpClient client)
    {
        FulfillmentOptions cfg = sp.GetRequiredService<IOptions<FulfillmentOptions>>().Value;
        if (cfg.RequestTimeout > TimeSpan.Zero)
        {
            client.Timeout = cfg.RequestTimeout;
        }
    }
}
