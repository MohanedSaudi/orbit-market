using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Application.IntegrationEventHandlers;
using Orbit.Modules.Payments.Infrastructure.Persistence;

namespace Orbit.Modules.Payments.Infrastructure.Messaging;

public static class PaymentsConsumers
{
    public const string ModuleName = PaymentsModule.ModuleName;

    public const string OrderingQueueName = "payments.on-ordering";

    public static IServiceCollection AddPaymentsConsumers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IIntegrationEventHandler<OrderCancelledIntegrationEvent>, OnOrderCancelledHandler>();

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<PaymentsDbContext>(
            queueName: OrderingQueueName,
            consumerModule: ModuleName,
            schema: PaymentsDbContext.SchemaName,
            publisherModule: "ordering",
            routingKeys:
            [
                OrderingEventTypes.OrderCancelled,
            ]));

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterPaymentsConsumedEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<OrderCancelledIntegrationEvent>(OrderingEventTypes.OrderCancelled, version: 1);

        return registry;
    }
}
