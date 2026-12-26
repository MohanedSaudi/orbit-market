using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Application.IntegrationEventHandlers;
using Orbit.Modules.Vendors.Infrastructure.Persistence;

namespace Orbit.Modules.Vendors.Infrastructure.Messaging;

public static class VendorsConsumers
{
    public const string ModuleName = VendorsModule.ModuleName;

    public const string OrderingQueueName = "vendors.on-ordering";

    public const string InventoryQueueName = "vendors.on-inventory";

    public const string ReviewsQueueName = "vendors.on-reviews";

    public static IServiceCollection AddVendorsConsumers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IIntegrationEventHandler<OrderCompletedIntegrationEvent>, OnOrderCompletedHandler>();
        services.AddScoped<IIntegrationEventHandler<LineCancelledIntegrationEvent>, OnLineCancelledHandler>();
        services.AddScoped<IIntegrationEventHandler<ReturnCompletedIntegrationEvent>, OnReturnCompletedHandler>();
        services.AddScoped<IIntegrationEventHandler<ItemMarkedDamagedIntegrationEvent>, OnItemMarkedDamagedHandler>();
        services.AddScoped<IIntegrationEventHandler<ReviewPublishedIntegrationEvent>, OnReviewPublishedHandler>();

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<VendorsDbContext>(
            queueName: OrderingQueueName,
            consumerModule: ModuleName,
            schema: VendorsDbContext.SchemaName,
            publisherModule: "ordering",
            routingKeys:
            [
                OrderingEventTypes.OrderCompleted,
                OrderingEventTypes.LineCancelled,
                OrderingEventTypes.ReturnCompleted,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<VendorsDbContext>(
            queueName: InventoryQueueName,
            consumerModule: ModuleName,
            schema: VendorsDbContext.SchemaName,
            publisherModule: "inventory",
            routingKeys:
            [
                InventoryEventTypes.ItemMarkedDamaged,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<VendorsDbContext>(
            queueName: ReviewsQueueName,
            consumerModule: ModuleName,
            schema: VendorsDbContext.SchemaName,
            publisherModule: "reviews",
            routingKeys:
            [
                ReviewEventTypes.ReviewPublished,
            ]));

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterVendorsConsumedEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        VendorsModule.RegisterIfAbsent<OrderCompletedIntegrationEvent>(registry, OrderingEventTypes.OrderCompleted, version: 1);
        VendorsModule.RegisterIfAbsent<LineCancelledIntegrationEvent>(registry, OrderingEventTypes.LineCancelled, version: 1);
        VendorsModule.RegisterIfAbsent<ReturnCompletedIntegrationEvent>(registry, OrderingEventTypes.ReturnCompleted, version: 1);
        VendorsModule.RegisterIfAbsent<ItemMarkedDamagedIntegrationEvent>(registry, InventoryEventTypes.ItemMarkedDamaged, version: 1);
        registry.Register<ReviewPublishedIntegrationEvent>(ReviewEventTypes.ReviewPublished, version: 1);

        return registry;
    }
}
