using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Application.IntegrationEventHandlers;
using Orbit.Modules.Ordering.Infrastructure.Persistence;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;

namespace Orbit.Modules.Ordering.Infrastructure.Messaging;

public static class OrderingConsumers
{
    public const string ModuleName = OrderingModule.ModuleName;

    public const string PaymentsQueueName = "ordering.on-payments";

    public const string InventoryQueueName = "ordering.on-inventory";

    public const string FulfillmentQueueName = "ordering.on-fulfillment";

    public static IServiceCollection AddOrderingConsumers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IIntegrationEventHandler<PaymentAuthorizedIntegrationEvent>, OnPaymentAuthorizedHandler>();
        services.AddScoped<IIntegrationEventHandler<PaymentFailedIntegrationEvent>, OnPaymentFailedHandler>();
        services.AddScoped<IIntegrationEventHandler<ReservationExpiredIntegrationEvent>, OnReservationExpiredHandler>();
        services.AddScoped<IIntegrationEventHandler<ShipmentCreatedIntegrationEvent>, OnShipmentCreatedHandler>();
        services.AddScoped<IIntegrationEventHandler<ShipmentDeliveredIntegrationEvent>, OnShipmentDeliveredHandler>();

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<OrderingDbContext>(
            queueName: PaymentsQueueName,
            consumerModule: ModuleName,
            schema: OrderingDbContext.SchemaName,
            publisherModule: "payments",
            routingKeys:
            [
                PaymentsEventTypes.PaymentAuthorized,
                PaymentsEventTypes.PaymentFailed,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<OrderingDbContext>(
            queueName: InventoryQueueName,
            consumerModule: ModuleName,
            schema: OrderingDbContext.SchemaName,
            publisherModule: "inventory",
            routingKeys:
            [
                InventoryEventTypes.ReservationExpired,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<OrderingDbContext>(
            queueName: FulfillmentQueueName,
            consumerModule: ModuleName,
            schema: OrderingDbContext.SchemaName,
            publisherModule: "fulfillment",
            routingKeys:
            [
                FulfillmentEventTypes.ShipmentCreated,
                FulfillmentEventTypes.ShipmentDelivered,
            ]));

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterOrderingConsumedEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<PaymentAuthorizedIntegrationEvent>(PaymentsEventTypes.PaymentAuthorized, version: 1);
        registry.Register<PaymentFailedIntegrationEvent>(PaymentsEventTypes.PaymentFailed, version: 1);
        registry.Register<ReservationExpiredIntegrationEvent>(InventoryEventTypes.ReservationExpired, version: 1);
        registry.Register<ShipmentCreatedIntegrationEvent>(FulfillmentEventTypes.ShipmentCreated, version: 1);
        registry.Register<ShipmentDeliveredIntegrationEvent>(FulfillmentEventTypes.ShipmentDelivered, version: 1);

        return registry;
    }
}
