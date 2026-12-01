using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Catalog.Application.IntegrationEventHandlers;
using Orbit.Modules.Catalog.Infrastructure.Persistence;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Catalog.Infrastructure.Messaging;

public static class CatalogConsumers
{
    public const string ModuleName = "catalog";

    public const string VendorsQueueName = "catalog.on-vendors";

    public static IServiceCollection AddCatalogConsumers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IIntegrationEventHandler<VendorApprovedIntegrationEvent>, OnVendorApprovedHandler>();
        services.AddScoped<IIntegrationEventHandler<VendorProfileChangedIntegrationEvent>, OnVendorProfileChangedHandler>();
        services.AddScoped<IIntegrationEventHandler<VendorSuspendedIntegrationEvent>, OnVendorSuspendedHandler>();
        services.AddScoped<IIntegrationEventHandler<VendorReinstatedIntegrationEvent>, OnVendorReinstatedHandler>();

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

        return registry;
    }
}
