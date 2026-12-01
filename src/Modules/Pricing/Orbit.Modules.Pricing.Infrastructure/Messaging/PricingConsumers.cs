using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Application.IntegrationEventHandlers;
using Orbit.Modules.Pricing.Infrastructure.Persistence;

namespace Orbit.Modules.Pricing.Infrastructure.Messaging;

public static class PricingConsumers
{
    public const string ModuleName = "pricing";

    public const string CatalogQueueName = "pricing.on-catalog";

    public static IServiceCollection AddPricingConsumers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IIntegrationEventHandler<ProductPublishedIntegrationEvent>, OnProductPublishedHandler>();

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<PricingDbContext>(
            queueName: CatalogQueueName,
            consumerModule: ModuleName,
            schema: PricingDbContext.SchemaName,
            publisherModule: "catalog",
            routingKeys:
            [
                CatalogEventTypes.ProductPublished,
            ]));

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterPricingConsumedEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<ProductPublishedIntegrationEvent>(CatalogEventTypes.ProductPublished, version: 1);

        return registry;
    }
}
