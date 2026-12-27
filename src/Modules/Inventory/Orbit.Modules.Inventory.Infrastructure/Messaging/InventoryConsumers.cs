using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Application.IntegrationEventHandlers;
using Orbit.Modules.Inventory.Infrastructure.Persistence;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Inventory.Infrastructure.Messaging;

public static class InventoryConsumers
{
    public const string ModuleName = "inventory";

    public const string CatalogQueueName = "inventory.on-catalog";

    public const string OrderingQueueName = "inventory.on-ordering";

    public const string VendorsQueueName = "inventory.on-vendors";

    public const string FulfillmentQueueName = "inventory.on-fulfillment";

    public static IServiceCollection AddInventoryConsumers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IIntegrationEventHandler<ProductPublishedIntegrationEvent>, OnProductPublishedHandler>();
        services.AddScoped<IIntegrationEventHandler<ProductUnpublishedIntegrationEvent>, OnProductUnpublishedHandler>();
        services.AddScoped<IIntegrationEventHandler<OrderGroupPlacedIntegrationEvent>, OnOrderGroupPlacedHandler>();
        services.AddScoped<IIntegrationEventHandler<OrderCancelledIntegrationEvent>, OnOrderCancelledHandler>();
        services.AddScoped<IIntegrationEventHandler<LineCancelledIntegrationEvent>, OnLineCancelledHandler>();
        services.AddScoped<IIntegrationEventHandler<VendorSuspendedIntegrationEvent>, OnVendorSuspendedHandler>();
        services.AddScoped<IIntegrationEventHandler<VendorReinstatedIntegrationEvent>, OnVendorReinstatedHandler>();
        services.AddScoped<IIntegrationEventHandler<ReturnReceivedIntegrationEvent>, OnReturnReceivedHandler>();

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<InventoryDbContext>(
            queueName: CatalogQueueName,
            consumerModule: ModuleName,
            schema: InventoryDbContext.SchemaName,
            publisherModule: "catalog",
            routingKeys:
            [
                CatalogEventTypes.ProductPublished,
                CatalogEventTypes.ProductUnpublished,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<InventoryDbContext>(
            queueName: OrderingQueueName,
            consumerModule: ModuleName,
            schema: InventoryDbContext.SchemaName,
            publisherModule: "ordering",
            routingKeys:
            [
                OrderingEventTypes.OrderGroupPlaced,
                OrderingEventTypes.OrderCancelled,
                OrderingEventTypes.LineCancelled,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<InventoryDbContext>(
            queueName: VendorsQueueName,
            consumerModule: ModuleName,
            schema: InventoryDbContext.SchemaName,
            publisherModule: "vendors",
            routingKeys:
            [
                VendorEventTypes.VendorSuspended,
                VendorEventTypes.VendorReinstated,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<InventoryDbContext>(
            queueName: FulfillmentQueueName,
            consumerModule: ModuleName,
            schema: InventoryDbContext.SchemaName,
            publisherModule: "fulfillment",
            routingKeys:
            [
                FulfillmentEventTypes.ReturnReceived,
            ]));

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterInventoryConsumedEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<ProductPublishedIntegrationEvent>(CatalogEventTypes.ProductPublished, version: 1);
        registry.Register<ProductUnpublishedIntegrationEvent>(CatalogEventTypes.ProductUnpublished, version: 1);
        registry.Register<OrderGroupPlacedIntegrationEvent>(OrderingEventTypes.OrderGroupPlaced, version: 1);
        registry.Register<OrderCancelledIntegrationEvent>(OrderingEventTypes.OrderCancelled, version: 1);
        registry.Register<LineCancelledIntegrationEvent>(OrderingEventTypes.LineCancelled, version: 1);
        registry.Register<VendorSuspendedIntegrationEvent>(VendorEventTypes.VendorSuspended, version: 1);
        registry.Register<VendorReinstatedIntegrationEvent>(VendorEventTypes.VendorReinstated, version: 1);
        registry.Register<ReturnReceivedIntegrationEvent>(FulfillmentEventTypes.ReturnReceived, version: 1);

        return registry;
    }
}
