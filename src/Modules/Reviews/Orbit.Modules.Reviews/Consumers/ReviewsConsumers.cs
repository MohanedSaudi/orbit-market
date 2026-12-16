using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Reviews.Persistence;

namespace Orbit.Modules.Reviews.Consumers;

public static class ReviewsConsumers
{
    public const string ModuleName = ReviewsModule.ModuleName;
    public const string FulfillmentQueueName = "reviews.on-fulfillment";
    public const string IdentityQueueName = "reviews.on-identity";
    public const string UserAnonymizedEventType = "identity.user-anonymized";

    public static IServiceCollection AddReviewsConsumers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IIntegrationEventHandler<ShipmentDeliveredIntegrationEvent>, OnShipmentDeliveredHandler>();
        services.AddScoped<IIntegrationEventHandler<UserAnonymizedIntegrationEvent>, OnUserAnonymizedHandler>();

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<ReviewsDbContext>(
            queueName: FulfillmentQueueName,
            consumerModule: ModuleName,
            schema: ReviewsDbContext.SchemaName,
            publisherModule: "fulfillment",
            routingKeys: [FulfillmentEventTypes.ShipmentDelivered]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<ReviewsDbContext>(
            queueName: IdentityQueueName,
            consumerModule: ModuleName,
            schema: ReviewsDbContext.SchemaName,
            publisherModule: "identity",
            routingKeys: [UserAnonymizedEventType]));

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterReviewsConsumedEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        ReviewsModule.RegisterIfAbsent<ShipmentDeliveredIntegrationEvent>(registry, FulfillmentEventTypes.ShipmentDelivered, version: 1);
        ReviewsModule.RegisterIfAbsent<UserAnonymizedIntegrationEvent>(registry, UserAnonymizedEventType, version: 1);

        return registry;
    }
}
