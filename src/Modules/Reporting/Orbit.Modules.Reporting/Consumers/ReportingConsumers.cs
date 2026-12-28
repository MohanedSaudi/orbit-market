using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Reporting.Persistence;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;

namespace Orbit.Modules.Reporting.Consumers;

public static class ReportingConsumers
{
    public const string ModuleName = ReportingModule.ModuleName;

    public const string OrderingQueueName = "reporting.on-ordering";
    public const string PaymentsQueueName = "reporting.on-payments";
    public const string PricingQueueName = "reporting.on-pricing";
    public const string ReviewsQueueName = "reporting.on-reviews";
    public const string AdsQueueName = "reporting.on-ads";

    public static IServiceCollection AddReportingConsumers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IIntegrationEventHandler<CheckoutStartedIntegrationEvent>, OnCheckoutStartedHandler>();
        services.AddScoped<IIntegrationEventHandler<OrderGroupPlacedIntegrationEvent>, OnOrderGroupPlacedHandler>();
        services.AddScoped<IIntegrationEventHandler<OrderCancelledIntegrationEvent>, OnOrderCancelledHandler>();
        services.AddScoped<IIntegrationEventHandler<LineCancelledIntegrationEvent>, OnLineCancelledHandler>();
        services.AddScoped<IIntegrationEventHandler<ReturnCompletedIntegrationEvent>, OnReturnCompletedHandler>();
        services.AddScoped<IIntegrationEventHandler<OrderCompletedIntegrationEvent>, OnOrderCompletedHandler>();

        services.AddScoped<IIntegrationEventHandler<PaymentCapturedIntegrationEvent>, OnPaymentCapturedHandler>();
        services.AddScoped<IIntegrationEventHandler<RefundIssuedIntegrationEvent>, OnRefundIssuedHandler>();
        services.AddScoped<IIntegrationEventHandler<EscrowReleasedIntegrationEvent>, OnEscrowReleasedHandler>();
        services.AddScoped<IIntegrationEventHandler<CommissionChargedIntegrationEvent>, OnCommissionChargedHandler>();

        services.AddScoped<IIntegrationEventHandler<CouponRedeemedIntegrationEvent>, OnCouponRedeemedHandler>();
        services.AddScoped<IIntegrationEventHandler<ReviewPublishedIntegrationEvent>, OnReviewPublishedHandler>();

        services.AddScoped<IIntegrationEventHandler<AdClickChargedIntegrationEvent>, OnAdClickChargedHandler>();
        services.AddScoped<IIntegrationEventHandler<InvalidClickDiscardedIntegrationEvent>, OnInvalidClickDiscardedHandler>();
        services.AddScoped<IIntegrationEventHandler<CampaignActivatedIntegrationEvent>, OnCampaignActivatedHandler>();
        services.AddScoped<IIntegrationEventHandler<CampaignPausedIntegrationEvent>, OnCampaignPausedHandler>();
        services.AddScoped<IIntegrationEventHandler<CampaignBudgetExhaustedIntegrationEvent>, OnCampaignBudgetExhaustedHandler>();
        services.AddScoped<IIntegrationEventHandler<PlacementExpiredIntegrationEvent>, OnPlacementExpiredHandler>();

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForDapper(
            queueName: OrderingQueueName,
            consumerModule: ModuleName,
            schema: ReportingDbContext.SchemaName,
            publisherModule: "ordering",
            routingKeys:
            [
                OrderingEventTypes.CheckoutStarted,
                OrderingEventTypes.OrderGroupPlaced,
                OrderingEventTypes.OrderCancelled,
                OrderingEventTypes.LineCancelled,
                OrderingEventTypes.ReturnCompleted,
                OrderingEventTypes.OrderCompleted,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForDapper(
            queueName: PaymentsQueueName,
            consumerModule: ModuleName,
            schema: ReportingDbContext.SchemaName,
            publisherModule: "payments",
            routingKeys:
            [
                PaymentsEventTypes.PaymentCaptured,
                PaymentsEventTypes.RefundIssued,
                PaymentsEventTypes.EscrowReleased,
                PaymentsEventTypes.CommissionCharged,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForDapper(
            queueName: PricingQueueName,
            consumerModule: ModuleName,
            schema: ReportingDbContext.SchemaName,
            publisherModule: "pricing",
            routingKeys:
            [
                PricingEventTypes.CouponRedeemed,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForDapper(
            queueName: ReviewsQueueName,
            consumerModule: ModuleName,
            schema: ReportingDbContext.SchemaName,
            publisherModule: "reviews",
            routingKeys:
            [
                ReviewEventTypes.ReviewPublished,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForDapper(
            queueName: AdsQueueName,
            consumerModule: ModuleName,
            schema: ReportingDbContext.SchemaName,
            publisherModule: "ads",
            routingKeys:
            [
                AdsEventTypes.AdClickCharged,
                AdsEventTypes.InvalidClickDiscarded,
                AdsEventTypes.CampaignActivated,
                AdsEventTypes.CampaignPaused,
                AdsEventTypes.CampaignBudgetExhausted,
                AdsEventTypes.PlacementExpired,
            ]));

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterReportingConsumedEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<CheckoutStartedIntegrationEvent>(OrderingEventTypes.CheckoutStarted, version: 1);
        registry.Register<OrderGroupPlacedIntegrationEvent>(OrderingEventTypes.OrderGroupPlaced, version: 1);
        registry.Register<OrderCancelledIntegrationEvent>(OrderingEventTypes.OrderCancelled, version: 1);
        registry.Register<LineCancelledIntegrationEvent>(OrderingEventTypes.LineCancelled, version: 1);
        registry.Register<ReturnCompletedIntegrationEvent>(OrderingEventTypes.ReturnCompleted, version: 1);
        registry.Register<OrderCompletedIntegrationEvent>(OrderingEventTypes.OrderCompleted, version: 1);

        registry.Register<PaymentCapturedIntegrationEvent>(PaymentsEventTypes.PaymentCaptured, version: 1);
        registry.Register<RefundIssuedIntegrationEvent>(PaymentsEventTypes.RefundIssued, version: 1);
        registry.Register<EscrowReleasedIntegrationEvent>(PaymentsEventTypes.EscrowReleased, version: 1);
        registry.Register<CommissionChargedIntegrationEvent>(PaymentsEventTypes.CommissionCharged, version: 1);

        registry.Register<CouponRedeemedIntegrationEvent>(PricingEventTypes.CouponRedeemed, version: 1);
        registry.Register<ReviewPublishedIntegrationEvent>(ReviewEventTypes.ReviewPublished, version: 1);

        registry.Register<AdClickChargedIntegrationEvent>(AdsEventTypes.AdClickCharged, version: 1);
        registry.Register<InvalidClickDiscardedIntegrationEvent>(AdsEventTypes.InvalidClickDiscarded, version: 1);
        registry.Register<CampaignActivatedIntegrationEvent>(AdsEventTypes.CampaignActivated, version: 1);
        registry.Register<CampaignPausedIntegrationEvent>(AdsEventTypes.CampaignPaused, version: 1);
        registry.Register<CampaignBudgetExhaustedIntegrationEvent>(AdsEventTypes.CampaignBudgetExhausted, version: 1);
        registry.Register<PlacementExpiredIntegrationEvent>(AdsEventTypes.PlacementExpired, version: 1);

        return registry;
    }
}
