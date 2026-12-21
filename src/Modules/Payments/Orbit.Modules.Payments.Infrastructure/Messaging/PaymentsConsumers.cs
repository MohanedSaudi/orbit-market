using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Application.IntegrationEventHandlers;
using Orbit.Modules.Payments.Infrastructure.Persistence;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Payments.Infrastructure.Messaging;

public static class PaymentsConsumers
{
    public const string ModuleName = PaymentsModule.ModuleName;

    public const string OrderingQueueName = "payments.on-ordering";

    public const string FulfillmentQueueName = "payments.on-fulfillment";

    public const string VendorsQueueName = "payments.on-vendors";

    public const string AdsQueueName = "payments.on-ads";

    public static IServiceCollection AddPaymentsConsumers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IIntegrationEventHandler<OrderCancelledIntegrationEvent>, OnOrderCancelledHandler>();
        services.AddScoped<IIntegrationEventHandler<LineCancelledIntegrationEvent>, OnLineCancelledHandler>();
        services.AddScoped<IIntegrationEventHandler<ReturnCompletedIntegrationEvent>, OnReturnCompletedHandler>();
        services.AddScoped<IIntegrationEventHandler<ReturnWindowClosedIntegrationEvent>, OnReturnWindowClosedHandler>();
        services.AddScoped<IIntegrationEventHandler<ShipmentCreatedIntegrationEvent>, OnShipmentCreatedHandler>();
        services.AddScoped<IIntegrationEventHandler<VendorSuspendedIntegrationEvent>, OnVendorSuspendedHandler>();
        services.AddScoped<IIntegrationEventHandler<VendorReinstatedIntegrationEvent>, OnVendorReinstatedHandler>();
        services.AddScoped<IIntegrationEventHandler<VendorTierChangedIntegrationEvent>, OnVendorTierChangedHandler>();
        services.AddScoped<IIntegrationEventHandler<VendorPlanChangedIntegrationEvent>, OnVendorPlanChangedHandler>();
        services.AddScoped<IIntegrationEventHandler<PlacementBookedIntegrationEvent>, OnPlacementBookedHandler>();
        services.AddScoped<IIntegrationEventHandler<AdSpendSettledIntegrationEvent>, OnAdSpendSettledHandler>();

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<PaymentsDbContext>(
            queueName: OrderingQueueName,
            consumerModule: ModuleName,
            schema: PaymentsDbContext.SchemaName,
            publisherModule: "ordering",
            routingKeys:
            [
                OrderingEventTypes.OrderCancelled,
                OrderingEventTypes.LineCancelled,
                OrderingEventTypes.ReturnCompleted,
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

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<PaymentsDbContext>(
            queueName: VendorsQueueName,
            consumerModule: ModuleName,
            schema: PaymentsDbContext.SchemaName,
            publisherModule: "vendors",
            routingKeys:
            [
                VendorEventTypes.VendorSuspended,
                VendorEventTypes.VendorReinstated,
                VendorEventTypes.VendorTierChanged,
                VendorEventTypes.VendorPlanChanged,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<PaymentsDbContext>(
            queueName: AdsQueueName,
            consumerModule: ModuleName,
            schema: PaymentsDbContext.SchemaName,
            publisherModule: "ads",
            routingKeys:
            [
                AdsEventTypes.PlacementBooked,
                AdsEventTypes.AdSpendSettled,
            ]));

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterPaymentsConsumedEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        RegisterIfAbsent<OrderCancelledIntegrationEvent>(registry, OrderingEventTypes.OrderCancelled, version: 1);
        RegisterIfAbsent<LineCancelledIntegrationEvent>(registry, OrderingEventTypes.LineCancelled, version: 1);
        RegisterIfAbsent<ReturnCompletedIntegrationEvent>(registry, OrderingEventTypes.ReturnCompleted, version: 1);
        RegisterIfAbsent<ReturnWindowClosedIntegrationEvent>(registry, OrderingEventTypes.ReturnWindowClosed, version: 1);
        RegisterIfAbsent<ShipmentCreatedIntegrationEvent>(registry, FulfillmentEventTypes.ShipmentCreated, version: 1);
        RegisterIfAbsent<VendorSuspendedIntegrationEvent>(registry, VendorEventTypes.VendorSuspended, version: 1);
        RegisterIfAbsent<VendorReinstatedIntegrationEvent>(registry, VendorEventTypes.VendorReinstated, version: 1);
        RegisterIfAbsent<VendorTierChangedIntegrationEvent>(registry, VendorEventTypes.VendorTierChanged, version: 1);
        RegisterIfAbsent<VendorPlanChangedIntegrationEvent>(registry, VendorEventTypes.VendorPlanChanged, version: 1);
        RegisterIfAbsent<PlacementBookedIntegrationEvent>(registry, AdsEventTypes.PlacementBooked, version: 1);
        RegisterIfAbsent<AdSpendSettledIntegrationEvent>(registry, AdsEventTypes.AdSpendSettled, version: 1);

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
