using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Catalog.Application.IntegrationEventHandlers;
using Orbit.Modules.Catalog.Infrastructure.Persistence;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Catalog.Infrastructure.Messaging;

public static class CatalogConsumers
{
    public const string ModuleName = "catalog";

    public const string VendorsQueueName = "catalog.on-vendors";

    public const string InventoryQueueName = "catalog.on-inventory";

    public const string PricingQueueName = "catalog.on-pricing";

    public const string ReviewsQueueName = "catalog.on-reviews";

    public static IServiceCollection AddCatalogConsumers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IIntegrationEventHandler<VendorApprovedIntegrationEvent>, OnVendorApprovedHandler>();
        services.AddScoped<IIntegrationEventHandler<VendorProfileChangedIntegrationEvent>, OnVendorProfileChangedHandler>();
        services.AddScoped<IIntegrationEventHandler<VendorSuspendedIntegrationEvent>, OnVendorSuspendedHandler>();
        services.AddScoped<IIntegrationEventHandler<VendorReinstatedIntegrationEvent>, OnVendorReinstatedHandler>();
        services.AddScoped<IIntegrationEventHandler<PriceChangedIntegrationEvent>, OnPriceChangedHandler>();
        services.AddScoped<IIntegrationEventHandler<StockAdjustedIntegrationEvent>, OnStockAdjustedHandler>();
        services.AddScoped<IIntegrationEventHandler<ReservationReleasedIntegrationEvent>, OnReservationReleasedHandler>();
        services.AddScoped<IIntegrationEventHandler<ReviewPublishedIntegrationEvent>, OnReviewPublishedHandler>();

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<CatalogDbContext>(
            queueName: VendorsQueueName,
            consumerModule: ModuleName,
            schema: CatalogDbContext.SchemaName,
            publisherModule: "vendors",
            routingKeys:
            [
                VendorEventTypes.VendorApproved,
                VendorEventTypes.VendorProfileChanged,
                VendorEventTypes.VendorSuspended,
                VendorEventTypes.VendorReinstated,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<CatalogDbContext>(
            queueName: PricingQueueName,
            consumerModule: ModuleName,
            schema: CatalogDbContext.SchemaName,
            publisherModule: "pricing",
            routingKeys:
            [
                PricingEventTypes.PriceChanged,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<CatalogDbContext>(
            queueName: InventoryQueueName,
            consumerModule: ModuleName,
            schema: CatalogDbContext.SchemaName,
            publisherModule: "inventory",
            routingKeys:
            [
                InventoryEventTypes.StockAdjusted,
                InventoryEventTypes.ReservationReleased,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<CatalogDbContext>(
            queueName: ReviewsQueueName,
            consumerModule: ModuleName,
            schema: CatalogDbContext.SchemaName,
            publisherModule: "reviews",
            routingKeys:
            [
                ReviewEventTypes.ReviewPublished,
            ]));

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterCatalogConsumedEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<VendorApprovedIntegrationEvent>(VendorEventTypes.VendorApproved, version: 1);
        registry.Register<VendorProfileChangedIntegrationEvent>(VendorEventTypes.VendorProfileChanged, version: 1);
        registry.Register<VendorSuspendedIntegrationEvent>(VendorEventTypes.VendorSuspended, version: 1);
        registry.Register<VendorReinstatedIntegrationEvent>(VendorEventTypes.VendorReinstated, version: 1);
        registry.Register<PriceChangedIntegrationEvent>(PricingEventTypes.PriceChanged, version: 1);
        registry.Register<StockAdjustedIntegrationEvent>(InventoryEventTypes.StockAdjusted, version: 1);
        registry.Register<ReservationReleasedIntegrationEvent>(InventoryEventTypes.ReservationReleased, version: 1);
        registry.Register<ReviewPublishedIntegrationEvent>(ReviewEventTypes.ReviewPublished, version: 1);

        return registry;
    }
}
