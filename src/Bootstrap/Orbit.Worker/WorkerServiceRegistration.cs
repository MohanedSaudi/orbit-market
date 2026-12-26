using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.BuildingBlocks.Infrastructure.Persistence.Partitioning;
using Orbit.Modules.Ads.Infrastructure;
using Orbit.Modules.Ads.Infrastructure.Jobs;
using Orbit.Modules.Ads.Infrastructure.Messaging;
using Orbit.Modules.Catalog.Infrastructure;
using Orbit.Modules.Catalog.Infrastructure.Messaging;
using Orbit.Modules.Fulfillment.Infrastructure;
using Orbit.Modules.Fulfillment.Infrastructure.Messaging;
using Orbit.Modules.Identity.Infrastructure;
using Orbit.Modules.Identity.Infrastructure.Jobs;
using Orbit.Modules.Identity.Infrastructure.Messaging;
using Orbit.Modules.Inventory.Infrastructure;
using Orbit.Modules.Inventory.Infrastructure.Jobs;
using Orbit.Modules.Inventory.Infrastructure.Messaging;
using Orbit.Modules.Notifications;
using Orbit.Modules.Notifications.Consumers;
using Orbit.Modules.Notifications.Jobs;
using Orbit.Modules.Ordering.Infrastructure;
using Orbit.Modules.Ordering.Infrastructure.Jobs;
using Orbit.Modules.Ordering.Infrastructure.Messaging;
using Orbit.Modules.Payments.Infrastructure;
using Orbit.Modules.Payments.Infrastructure.Jobs;
using Orbit.Modules.Payments.Infrastructure.Messaging;
using Orbit.Modules.Pricing.Infrastructure;
using Orbit.Modules.Pricing.Infrastructure.Jobs;
using Orbit.Modules.Pricing.Infrastructure.Messaging;
using Orbit.Modules.Reporting;
using Orbit.Modules.Reporting.Consumers;
using Orbit.Modules.Reviews;
using Orbit.Modules.Reviews.Consumers;
using Orbit.Modules.Vendors.Infrastructure;
using Orbit.Modules.Vendors.Infrastructure.Jobs;
using Orbit.Modules.Vendors.Infrastructure.Messaging;
using Orbit.Worker.Jobs;
using Orbit.Worker.Messaging;
using Orbit.Worker.Outbox;

namespace Orbit.Worker;

internal static class WorkerServiceRegistration
{
    public static IServiceCollection AddOrbitWorkerServices(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        services.AddOrbitPersistence();

        IntegrationEventTypeRegistry eventTypeRegistry = BuildEventTypeRegistry();
        services.AddSingleton(eventTypeRegistry);
        services.AddSingleton<IIntegrationEventTypeRegistry>(eventTypeRegistry);

        string? orbitConnectionString = configuration.GetConnectionString("orbit");
        if (!string.IsNullOrWhiteSpace(orbitConnectionString))
        {
            RegisterModulesAndConsumers(services, orbitConnectionString, configuration);
            RegisterOutboxSchemas(services);
            RegisterPartitioning(services);
            RegisterRecurringJobs(services);
        }
        else if (!environment.IsDevelopment())
        {
            throw new InvalidOperationException("ConnectionStrings:orbit is required for Orbit.Worker outside Development.");
        }

        string? hangfireConnectionString = ResolveHangfireConnectionString(configuration);
        if (!string.IsNullOrWhiteSpace(hangfireConnectionString))
        {
            HangfireJobOptions hangfireOptions = new()
            {
                ConnectionString = hangfireConnectionString,
            };
            configuration.GetSection(HangfireJobOptions.SectionName).Bind(hangfireOptions);
            services.AddOrbitHangfireWorker(hangfireOptions);
            services.AddSingleton<INotificationRetryScheduler, HangfireNotificationRetryScheduler>();
        }

        string? rabbitMqConnectionString = configuration.GetConnectionString("rabbitmq");
        if (!string.IsNullOrWhiteSpace(rabbitMqConnectionString))
        {
            services.AddOrbitRabbitMqPublisher(new RabbitMqOptions
            {
                ConnectionString = rabbitMqConnectionString,
                // Outbox emits lifecycle events that may have zero bound consumer queues (e.g. identity.password-changed).
                Mandatory = false,
            });
            services.AddHostedService<RabbitMqTopologyStartupHostedService>();
            services.AddOrbitOutboxPublisherWorker(new OutboxPublisherOptions());

            RabbitMqConsumerOptions consumerOptions = new();
            configuration.GetSection(RabbitMqConsumerOptions.SectionName).Bind(consumerOptions);
            services.AddOrbitRabbitMqConsumer(consumerOptions);
        }

        return services;
    }

    internal static string? ResolveHangfireConnectionString(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration.GetConnectionString("orbit-jobs")
            ?? configuration.GetConnectionString("hangfire");
    }

    private static IntegrationEventTypeRegistry BuildEventTypeRegistry()
    {
        IntegrationEventTypeRegistry registry = new();
        registry.RegisterIdentityIntegrationEvents();
        registry.RegisterIdentityConsumedEvents();
        registry.RegisterVendorsIntegrationEvents();
        registry.RegisterVendorsConsumedEvents();
        registry.RegisterCatalogIntegrationEvents();
        registry.RegisterCatalogConsumedEvents();
        registry.RegisterInventoryIntegrationEvents();
        registry.RegisterInventoryConsumedEvents();
        registry.RegisterPricingIntegrationEvents();
        registry.RegisterPricingConsumedEvents();
        registry.RegisterPaymentsIntegrationEvents();
        registry.RegisterPaymentsConsumedEvents();
        registry.RegisterOrderingIntegrationEvents();
        registry.RegisterOrderingConsumedEvents();
        registry.RegisterFulfillmentIntegrationEvents();
        registry.RegisterFulfillmentConsumedEvents();
        registry.RegisterAdsIntegrationEvents();
        registry.RegisterAdsConsumedEvents();
        registry.RegisterNotificationsConsumedEvents();
        registry.RegisterReportingConsumedEvents();
        registry.RegisterReviewsIntegrationEvents();
        registry.RegisterReviewsConsumedEvents();
        return registry;
    }

    private static void RegisterModulesAndConsumers(
        IServiceCollection services,
        string orbitConnectionString,
        IConfiguration configuration)
    {
        // Modules that already call Add*Consumers() internally: Identity, Catalog, Inventory, Pricing, Payments, Fulfillment, Ads.
        // Modules that require explicit Add*Consumers() here: Vendors, Ordering, Notifications, Reporting, Reviews.
        services.AddIdentityModule(orbitConnectionString, configuration);
        services.AddVendorsModule(orbitConnectionString, configuration);
        services.AddVendorsConsumers();
        services.AddCatalogModule(orbitConnectionString, configuration);
        services.AddInventoryModule(orbitConnectionString, configuration);
        services.AddPricingModule(orbitConnectionString, configuration);
        services.AddPaymentsModule(orbitConnectionString, configuration);
        services.AddOrderingModule(orbitConnectionString);
        services.AddOrderingConsumers();
        services.AddFulfillmentModule(orbitConnectionString, configuration);
        services.AddAdsModule(orbitConnectionString, configuration);
        services.AddNotificationsModule(orbitConnectionString, configuration);
        services.AddNotificationsConsumers();
        services.AddReportingModule(orbitConnectionString, configuration);
        services.AddReportingConsumers();
        services.AddReviewsModule(orbitConnectionString, configuration);
        services.AddReviewsConsumers();
    }

    private static void RegisterOutboxSchemas(IServiceCollection services)
    {
        services.AddOutboxSchema(
            IdentityModule.ModuleName,
            IdentityModule.SchemaName,
            static sp => sp.GetRequiredService<IDbConnectionFactory>());
        services.AddOutboxSchema(
            OrderingModule.ModuleName,
            OrderingModule.SchemaName,
            static sp => sp.GetRequiredService<IDbConnectionFactory>());
        services.AddOutboxSchema(
            PaymentsModule.ModuleName,
            PaymentsModule.SchemaName,
            static sp => sp.GetRequiredService<IDbConnectionFactory>());
        services.AddOutboxSchema(
            PricingModule.ModuleName,
            PricingModule.SchemaName,
            static sp => sp.GetRequiredService<IDbConnectionFactory>());
        services.AddOutboxSchema(
            VendorsModule.ModuleName,
            VendorsModule.SchemaName,
            static sp => sp.GetRequiredService<IDbConnectionFactory>());
        services.AddOutboxSchema(
            ReviewsModule.ModuleName,
            ReviewsModule.SchemaName,
            static sp => sp.GetRequiredService<IDbConnectionFactory>());
        services.AddOutboxSchema(
            CatalogModule.ModuleName,
            CatalogModule.SchemaName,
            static sp => sp.GetRequiredService<IDbConnectionFactory>());
        services.AddOutboxSchema(
            InventoryModule.ModuleName,
            InventoryModule.SchemaName,
            static sp => sp.GetRequiredService<IDbConnectionFactory>());
        services.AddOutboxSchema(
            FulfillmentModule.ModuleName,
            FulfillmentModule.SchemaName,
            static sp => sp.GetRequiredService<IDbConnectionFactory>());
        services.AddOutboxSchema(
            AdsModule.ModuleName,
            AdsModule.SchemaName,
            static sp => sp.GetRequiredService<IDbConnectionFactory>());
    }

    private static void RegisterPartitioning(IServiceCollection services)
    {
        PartitionedTableSpec[] partitionedTables =
        [
            OrbitPartitionedTables.SubOrders,
            OrbitPartitionedTables.JournalEntries,
            OrbitPartitionedTables.Outbox(IdentityModule.SchemaName),
            OrbitPartitionedTables.Outbox(OrderingModule.SchemaName),
            OrbitPartitionedTables.Outbox(PaymentsModule.SchemaName),
            OrbitPartitionedTables.Outbox(PricingModule.SchemaName),
            OrbitPartitionedTables.Outbox(VendorsModule.SchemaName),
            OrbitPartitionedTables.Outbox(ReviewsModule.SchemaName),
            OrbitPartitionedTables.Outbox(CatalogModule.SchemaName),
            OrbitPartitionedTables.Outbox(InventoryModule.SchemaName),
            OrbitPartitionedTables.Outbox(FulfillmentModule.SchemaName),
            OrbitPartitionedTables.Outbox(AdsModule.SchemaName),
        ];
        services.AddOrbitPartitioning(partitionedTables);
    }

    private static void RegisterRecurringJobs(IServiceCollection services)
    {
        services.AddOrbitRecurringJob<IdentityAnonymizeUsersWorkerJob>(
            AnonymizeUsersJob.JobId,
            AnonymizeUsersJob.DefaultCronExpression);
        services.AddOrbitRecurringJob<OrderingExpireCartsWorkerJob>(
            ExpireCartsJob.JobId,
            ExpireCartsJob.DefaultCronExpression);
        services.AddOrbitRecurringJob<OrderingCloseReturnWindowsWorkerJob>(
            CloseReturnWindowsJob.JobId,
            CloseReturnWindowsJob.DefaultCronExpression);
        services.AddOrbitRecurringJob<InventoryExpireReservationsWorkerJob>(
            ExpireReservationsJob.JobId,
            ExpireReservationsJob.DefaultCronExpression);
        services.AddOrbitRecurringJob<PaymentsReconciliationWorkerJob>(
            ReconciliationJob.JobId,
            ReconciliationJob.DefaultCronExpression);
        services.AddOrbitRecurringJob<PaymentsBuildPayoutBatchWorkerJob>(
            BuildPayoutBatchJob.JobId,
            BuildPayoutBatchJob.DefaultCronExpression);
        services.AddOrbitRecurringJob<NotificationsRetryFailedWorkerJob>(
            RetryFailedNotificationsJob.JobId,
            RetryFailedNotificationsJob.DefaultCronExpression);
        services.AddOrbitRecurringJob<PricingExpirePromotionsWorkerJob>(
            ExpirePromotionsJob.JobId,
            ExpirePromotionsJob.DefaultCronExpression);
        services.AddOrbitRecurringJob<VendorsRecalculateTiersWorkerJob>(
            RecalculateTiersJob.JobId,
            RecalculateTiersJob.DefaultCronExpression);
        services.AddOrbitRecurringJob<AdsExpirePlacementsWorkerJob>(
            ExpirePlacementsJob.JobId,
            ExpirePlacementsJob.DefaultCronExpression);
        services.AddOrbitRecurringJob<AdsDailyBudgetResetWorkerJob>(
            DailyBudgetResetJob.JobId,
            DailyBudgetResetJob.DefaultCronExpression);
        services.AddOrbitRecurringJob<AdsAdSpendSettlementWorkerJob>(
            AdSpendSettlementJob.JobId,
            AdSpendSettlementJob.DefaultCronExpression);
        services.AddOrbitRecurringJob<AdsQualityScoreRefreshWorkerJob>(
            QualityScoreRefreshJob.JobId,
            QualityScoreRefreshJob.DefaultCronExpression);
        services.AddOrbitRecurringJob<PersistencePartitionPreCreationWorkerJob>(
            PartitionPreCreationJob.JobId,
            PartitionPreCreationJob.DefaultCronExpression);
    }
}
