using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Application.IntegrationEventHandlers;
using Orbit.Modules.Payments.Infrastructure.Persistence;

namespace Orbit.Modules.Payments.Infrastructure.Messaging;

public static class PaymentsConsumers
{
    public const string ModuleName = PaymentsModule.ModuleName;

    public const string OrderingQueueName = "payments.on-ordering";

    public const string FulfillmentQueueName = "payments.on-fulfillment";

    public static IServiceCollection AddPaymentsConsumers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IIntegrationEventHandler<OrderCancelledIntegrationEvent>, OnOrderCancelledHandler>();
        services.AddScoped<IIntegrationEventHandler<ReturnWindowClosedIntegrationEvent>, OnReturnWindowClosedHandler>();
        services.AddScoped<IIntegrationEventHandler<ShipmentCreatedIntegrationEvent>, OnShipmentCreatedHandler>();

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<PaymentsDbContext>(
            queueName: OrderingQueueName,
            consumerModule: ModuleName,
            schema: PaymentsDbContext.SchemaName,
            publisherModule: "ordering",
            routingKeys:
            [
                OrderingEventTypes.OrderCancelled,
                OrderingEventTypes.ReturnWindowClosed,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<PaymentsDbContext>(
            queueName: FulfillmentQueueName,
            consumerModule: ModuleName,
            schema: PaymentsDbContext.SchemaName,
            publisherModule: "fulfillment",
            routingKeys:
            [
                FulfillmentEventTypes.ShipmentCreated,
            ]));

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterPaymentsConsumedEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        RegisterIfAbsent<OrderCancelledIntegrationEvent>(registry, OrderingEventTypes.OrderCancelled, version: 1);
        RegisterIfAbsent<ReturnWindowClosedIntegrationEvent>(registry, OrderingEventTypes.ReturnWindowClosed, version: 1);
        RegisterIfAbsent<ShipmentCreatedIntegrationEvent>(registry, FulfillmentEventTypes.ShipmentCreated, version: 1);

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
