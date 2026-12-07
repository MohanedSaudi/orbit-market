using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Application.IntegrationEventHandlers;
using Orbit.Modules.Pricing.Infrastructure.Persistence;

namespace Orbit.Modules.Pricing.Infrastructure.Messaging;

public static class PricingConsumers
{
    public const string ModuleName = "pricing";

    public const string CatalogQueueName = "pricing.on-catalog";

    public const string OrderingQueueName = "pricing.on-ordering";

    public const string PaymentsQueueName = "pricing.on-payments";

    public static IServiceCollection AddPricingConsumers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IIntegrationEventHandler<ProductPublishedIntegrationEvent>, OnProductPublishedHandler>();
        services.AddScoped<IIntegrationEventHandler<OrderGroupPlacedIntegrationEvent>, OnOrderGroupPlacedHandler>();
        services.AddScoped<IIntegrationEventHandler<OrderCancelledIntegrationEvent>, OnOrderCancelledHandler>();
        services.AddScoped<IIntegrationEventHandler<OrderGroupRejectedIntegrationEvent>, OnOrderGroupRejectedHandler>();
        services.AddScoped<IIntegrationEventHandler<PaymentFailedIntegrationEvent>, OnPaymentFailedHandler>();

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<PricingDbContext>(
            queueName: CatalogQueueName,
            consumerModule: ModuleName,
            schema: PricingDbContext.SchemaName,
            publisherModule: "catalog",
            routingKeys:
            [
                CatalogEventTypes.ProductPublished,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<PricingDbContext>(
            queueName: OrderingQueueName,
            consumerModule: ModuleName,
            schema: PricingDbContext.SchemaName,
            publisherModule: "ordering",
            routingKeys:
            [
                OrderingEventTypes.OrderGroupPlaced,
                OrderingEventTypes.OrderCancelled,
                OrderingEventTypes.OrderGroupRejected,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<PricingDbContext>(
            queueName: PaymentsQueueName,
            consumerModule: ModuleName,
            schema: PricingDbContext.SchemaName,
            publisherModule: "payments",
            routingKeys:
            [
                PaymentsEventTypes.PaymentFailed,
            ]));

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterPricingConsumedEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        RegisterIfAbsent<ProductPublishedIntegrationEvent>(registry, CatalogEventTypes.ProductPublished, version: 1);
        RegisterIfAbsent<OrderGroupPlacedIntegrationEvent>(registry, OrderingEventTypes.OrderGroupPlaced, version: 1);
        RegisterIfAbsent<OrderCancelledIntegrationEvent>(registry, OrderingEventTypes.OrderCancelled, version: 1);
        RegisterIfAbsent<OrderGroupRejectedIntegrationEvent>(registry, OrderingEventTypes.OrderGroupRejected, version: 1);
        RegisterIfAbsent<PaymentFailedIntegrationEvent>(registry, PaymentsEventTypes.PaymentFailed, version: 1);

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
