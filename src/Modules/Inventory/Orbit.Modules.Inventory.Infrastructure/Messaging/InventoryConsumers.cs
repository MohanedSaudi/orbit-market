using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Application.IntegrationEventHandlers;
using Orbit.Modules.Inventory.Infrastructure.Persistence;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;

namespace Orbit.Modules.Inventory.Infrastructure.Messaging;

public static class InventoryConsumers
{
    public const string ModuleName = "inventory";

    public const string CatalogQueueName = "inventory.on-catalog";

    public const string OrderingQueueName = "inventory.on-ordering";

    public static IServiceCollection AddInventoryConsumers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IIntegrationEventHandler<ProductPublishedIntegrationEvent>, OnProductPublishedHandler>();
        services.AddScoped<IIntegrationEventHandler<OrderCancelledIntegrationEvent>, OnOrderCancelledHandler>();

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<InventoryDbContext>(
            queueName: CatalogQueueName,
            consumerModule: ModuleName,
            schema: InventoryDbContext.SchemaName,
            publisherModule: "catalog",
            routingKeys:
            [
                CatalogEventTypes.ProductPublished,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<InventoryDbContext>(
            queueName: OrderingQueueName,
            consumerModule: ModuleName,
            schema: InventoryDbContext.SchemaName,
            publisherModule: "ordering",
            routingKeys:
            [
                OrderingEventTypes.OrderCancelled,
            ]));

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterInventoryConsumedEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<ProductPublishedIntegrationEvent>(CatalogEventTypes.ProductPublished, version: 1);
        registry.Register<OrderCancelledIntegrationEvent>(OrderingEventTypes.OrderCancelled, version: 1);

        return registry;
    }
}
