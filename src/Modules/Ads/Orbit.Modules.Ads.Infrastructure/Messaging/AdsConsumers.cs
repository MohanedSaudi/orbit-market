using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Ads.Application.IntegrationEventHandlers;
using Orbit.Modules.Ads.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Ads.Infrastructure.Messaging;

public static class AdsConsumers
{
    public const string ModuleName = "ads";
    public const string InventoryQueueName = "ads.on-inventory";
    public const string CatalogQueueName = "ads.on-catalog";
    public const string VendorsQueueName = "ads.on-vendors";

    public static IServiceCollection AddAdsConsumers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IIntegrationEventHandler<StockAdjustedIntegrationEvent>, OnStockAdjustedPauseCampaignsHandler>();
        services.AddScoped<IIntegrationEventHandler<ProductUnpublishedIntegrationEvent>, OnProductUnpublishedPauseCampaignsHandler>();
        services.AddScoped<IIntegrationEventHandler<VendorSuspendedIntegrationEvent>, OnVendorSuspendedPauseCampaignsHandler>();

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

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterAdsConsumedEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<StockAdjustedIntegrationEvent>(InventoryEventTypes.StockAdjusted, version: 1);
        registry.Register<ProductUnpublishedIntegrationEvent>(CatalogEventTypes.ProductUnpublished, version: 1);
        registry.Register<VendorSuspendedIntegrationEvent>(VendorEventTypes.VendorSuspended, version: 1);

        return registry;
    }
}
