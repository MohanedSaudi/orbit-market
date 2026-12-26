using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Ads.Application.IntegrationEventHandlers;
using Orbit.Modules.Ads.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Ads.Infrastructure.Messaging;

public static class AdsConsumers
{
    public const string ModuleName = "ads";
    public const string InventoryQueueName = "ads.on-inventory";
    public const string CatalogQueueName = "ads.on-catalog";
    public const string VendorsQueueName = "ads.on-vendors";
    public const string PaymentsQueueName = "ads.on-payments";

    public static IServiceCollection AddAdsConsumers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IIntegrationEventHandler<StockAdjustedIntegrationEvent>, OnStockAdjustedPauseCampaignsHandler>();
        services.AddScoped<IIntegrationEventHandler<ProductUnpublishedIntegrationEvent>, OnProductUnpublishedPauseCampaignsHandler>();
        services.AddScoped<IIntegrationEventHandler<VendorSuspendedIntegrationEvent>, OnVendorSuspendedPauseCampaignsHandler>();
        services.AddScoped<IIntegrationEventHandler<AdTopUpPaidIntegrationEvent>, OnAdTopUpPaidHandler>();

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<AdsDbContext>(
            queueName: InventoryQueueName,
            consumerModule: ModuleName,
            schema: AdsDbContext.SchemaName,
            publisherModule: "inventory",
            routingKeys: [InventoryEventTypes.StockAdjusted]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<AdsDbContext>(
            queueName: CatalogQueueName,
            consumerModule: ModuleName,
            schema: AdsDbContext.SchemaName,
            publisherModule: "catalog",
            routingKeys: [CatalogEventTypes.ProductUnpublished]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<AdsDbContext>(
            queueName: VendorsQueueName,
            consumerModule: ModuleName,
            schema: AdsDbContext.SchemaName,
            publisherModule: "vendors",
            routingKeys: [VendorEventTypes.VendorSuspended]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<AdsDbContext>(
            queueName: PaymentsQueueName,
            consumerModule: ModuleName,
            schema: AdsDbContext.SchemaName,
            publisherModule: "payments",
            routingKeys: [PaymentsEventTypes.AdTopUpPaid]));

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterAdsConsumedEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        RegisterIfAbsent<StockAdjustedIntegrationEvent>(registry, InventoryEventTypes.StockAdjusted, version: 1);
        RegisterIfAbsent<ProductUnpublishedIntegrationEvent>(registry, CatalogEventTypes.ProductUnpublished, version: 1);
        RegisterIfAbsent<VendorSuspendedIntegrationEvent>(registry, VendorEventTypes.VendorSuspended, version: 1);
        RegisterIfAbsent<AdTopUpPaidIntegrationEvent>(registry, PaymentsEventTypes.AdTopUpPaid, version: 1);

        return registry;
    }

    private static void RegisterIfAbsent<TEvent>(
        IntegrationEventTypeRegistry registry,
        string eventType,
        int version)
        where TEvent : class
    {
        if (registry.TryResolve(eventType, version, out Type? existing) && existing == typeof(TEvent))
        {
            return;
        }

        registry.Register<TEvent>(eventType, version);
    }
}
