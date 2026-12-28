using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Fulfillment.Application.IntegrationEventHandlers;
using Orbit.Modules.Fulfillment.Infrastructure.Persistence;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;

namespace Orbit.Modules.Fulfillment.Infrastructure.Messaging;

public static class FulfillmentConsumers
{
    public const string ModuleName = FulfillmentModule.ModuleName;

    public const string OrderingQueueName = "fulfillment.on-ordering";
    public const string IdentityQueueName = "fulfillment.on-identity";
    private const string UserAnonymizedEventType = "identity.user-anonymized";

    public static IServiceCollection AddFulfillmentConsumers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IIntegrationEventHandler<OrderConfirmedIntegrationEvent>, OnOrderConfirmedHandler>();
        services.AddScoped<IIntegrationEventHandler<ReturnApprovedIntegrationEvent>, OnReturnApprovedHandler>();
        services.AddScoped<IIntegrationEventHandler<UserAnonymizedIntegrationEvent>, OnUserAnonymizedHandler>();

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<FulfillmentDbContext>(
            queueName: OrderingQueueName,
            consumerModule: ModuleName,
            schema: FulfillmentDbContext.SchemaName,
            publisherModule: "ordering",
            routingKeys:
            [
                OrderingEventTypes.OrderConfirmed,
                OrderingEventTypes.ReturnApproved,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<FulfillmentDbContext>(
            queueName: IdentityQueueName,
            consumerModule: ModuleName,
            schema: FulfillmentDbContext.SchemaName,
            publisherModule: "identity",
            routingKeys:
            [
                UserAnonymizedEventType,
            ]));

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterFulfillmentConsumedEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<OrderConfirmedIntegrationEvent>(OrderingEventTypes.OrderConfirmed, version: 1);
        registry.Register<ReturnApprovedIntegrationEvent>(OrderingEventTypes.ReturnApproved, version: 1);
        registry.Register<UserAnonymizedIntegrationEvent>(UserAnonymizedEventType, version: 1);

        return registry;
    }
}
