using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Application.IntegrationEventHandlers;
using Orbit.Modules.Ordering.Infrastructure.Persistence;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Ordering.Infrastructure.Messaging;

public static class OrderingConsumers
{
    public const string ModuleName = OrderingModule.ModuleName;

    public const string IdentityQueueName = "ordering.on-identity";

    public const string PaymentsQueueName = "ordering.on-payments";

    public const string InventoryQueueName = "ordering.on-inventory";

    public const string FulfillmentQueueName = "ordering.on-fulfillment";

    public const string VendorsQueueName = "ordering.on-vendors";

    private const string UserAnonymizedEventType = "identity.user-anonymized";

    public static IServiceCollection AddOrderingConsumers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IIntegrationEventHandler<UserAnonymizedIntegrationEvent>, OnUserAnonymizedHandler>();
        services.AddScoped<IIntegrationEventHandler<PaymentAuthorizedIntegrationEvent>, OnPaymentAuthorizedHandler>();
        services.AddScoped<IIntegrationEventHandler<PaymentFailedIntegrationEvent>, OnPaymentFailedHandler>();
        services.AddScoped<IIntegrationEventHandler<ChargebackOpenedIntegrationEvent>, OnChargebackOpenedHandler>();
        services.AddScoped<IIntegrationEventHandler<ReservationExpiredIntegrationEvent>, OnReservationExpiredHandler>();
        services.AddScoped<IIntegrationEventHandler<ShipmentCreatedIntegrationEvent>, OnShipmentCreatedHandler>();
        services.AddScoped<IIntegrationEventHandler<ShipmentDeliveredIntegrationEvent>, OnShipmentDeliveredHandler>();
        services.AddScoped<IIntegrationEventHandler<ReturnReceivedIntegrationEvent>, OnReturnReceivedHandler>();
        services.AddScoped<IIntegrationEventHandler<VendorSuspendedIntegrationEvent>, OnVendorSuspendedHandler>();
        services.AddScoped<IIntegrationEventHandler<VendorReinstatedIntegrationEvent>, OnVendorReinstatedHandler>();

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<OrderingDbContext>(
            queueName: IdentityQueueName,
            consumerModule: ModuleName,
            schema: OrderingDbContext.SchemaName,
            publisherModule: "identity",
            routingKeys:
            [
                UserAnonymizedEventType,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<OrderingDbContext>(
            queueName: PaymentsQueueName,
            consumerModule: ModuleName,
            schema: OrderingDbContext.SchemaName,
            publisherModule: "payments",
            routingKeys:
            [
                PaymentsEventTypes.PaymentAuthorized,
                PaymentsEventTypes.PaymentFailed,
                PaymentsEventTypes.ChargebackOpened,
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
                FulfillmentEventTypes.ReturnReceived,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<OrderingDbContext>(
            queueName: VendorsQueueName,
            consumerModule: ModuleName,
            schema: OrderingDbContext.SchemaName,
            publisherModule: "vendors",
            routingKeys:
            [
                VendorEventTypes.VendorSuspended,
                VendorEventTypes.VendorReinstated,
            ]));

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterOrderingConsumedEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<UserAnonymizedIntegrationEvent>(UserAnonymizedEventType, version: 1);
        registry.Register<PaymentAuthorizedIntegrationEvent>(PaymentsEventTypes.PaymentAuthorized, version: 1);
        registry.Register<PaymentFailedIntegrationEvent>(PaymentsEventTypes.PaymentFailed, version: 1);
        registry.Register<ChargebackOpenedIntegrationEvent>(PaymentsEventTypes.ChargebackOpened, version: 1);
        registry.Register<ReservationExpiredIntegrationEvent>(InventoryEventTypes.ReservationExpired, version: 1);
        registry.Register<ShipmentCreatedIntegrationEvent>(FulfillmentEventTypes.ShipmentCreated, version: 1);
        registry.Register<ShipmentDeliveredIntegrationEvent>(FulfillmentEventTypes.ShipmentDelivered, version: 1);
        registry.Register<ReturnReceivedIntegrationEvent>(FulfillmentEventTypes.ReturnReceived, version: 1);
        registry.Register<VendorSuspendedIntegrationEvent>(VendorEventTypes.VendorSuspended, version: 1);
        registry.Register<VendorReinstatedIntegrationEvent>(VendorEventTypes.VendorReinstated, version: 1);

        return registry;
    }
}
