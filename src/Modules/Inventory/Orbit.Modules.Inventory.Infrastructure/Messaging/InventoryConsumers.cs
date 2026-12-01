using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Application.IntegrationEventHandlers;
using Orbit.Modules.Inventory.Infrastructure.Persistence;

namespace Orbit.Modules.Inventory.Infrastructure.Messaging;

public static class InventoryConsumers
{
    public const string ModuleName = "inventory";

    public const string CatalogQueueName = "inventory.on-catalog";

    public static IServiceCollection AddInventoryConsumers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IIntegrationEventHandler<ProductPublishedIntegrationEvent>, OnProductPublishedHandler>();

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<InventoryDbContext>(
            queueName: CatalogQueueName,
            consumerModule: ModuleName,
            schema: InventoryDbContext.SchemaName,
            publisherModule: "catalog",
            routingKeys:
            [
                CatalogEventTypes.ProductPublished,
            ]));

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterInventoryConsumedEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<ProductPublishedIntegrationEvent>(CatalogEventTypes.ProductPublished, version: 1);

        return registry;
    }
}
