using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Notifications.Persistence;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Notifications.Consumers;

public static class NotificationsConsumers
{
    public const string ModuleName = NotificationsModule.ModuleName;

    public const string IdentityQueueName = "notifications.on-identity";
    public const string VendorsQueueName = "notifications.on-vendors";
    public const string OrderingQueueName = "notifications.on-ordering";
    public const string PaymentsQueueName = "notifications.on-payments";
    public const string InventoryQueueName = "notifications.on-inventory";
    public const string ReviewsQueueName = "notifications.on-reviews";
    public const string AdsQueueName = "notifications.on-ads";
    public const string PricingQueueName = "notifications.on-pricing";

    public static IServiceCollection AddNotificationsConsumers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IIntegrationEventHandler<UserRegisteredIntegrationEvent>, OnUserRegisteredHandler>();
        services.AddScoped<IIntegrationEventHandler<EmailVerifiedIntegrationEvent>, OnEmailVerifiedHandler>();
        services.AddScoped<IIntegrationEventHandler<SecurityIncidentRaisedIntegrationEvent>, OnSecurityIncidentRaisedHandler>();
        services.AddScoped<IIntegrationEventHandler<UserDeletionRequestedIntegrationEvent>, OnUserDeletionRequestedHandler>();
        services.AddScoped<IIntegrationEventHandler<UserAnonymizedIntegrationEvent>, OnUserAnonymizedHandler>();

        services.AddScoped<IIntegrationEventHandler<VendorApplicationSubmittedIntegrationEvent>, OnVendorApplicationSubmittedHandler>();
        services.AddScoped<IIntegrationEventHandler<VendorApprovedIntegrationEvent>, OnVendorApprovedHandler>();
        services.AddScoped<IIntegrationEventHandler<VendorRejectedIntegrationEvent>, OnVendorRejectedHandler>();
        services.AddScoped<IIntegrationEventHandler<VendorSuspendedIntegrationEvent>, OnVendorSuspendedHandler>();
        services.AddScoped<IIntegrationEventHandler<VendorTierChangedIntegrationEvent>, OnVendorTierChangedHandler>();
        services.AddScoped<IIntegrationEventHandler<VendorPlanChangedIntegrationEvent>, OnVendorPlanChangedHandler>();

        services.AddScoped<IIntegrationEventHandler<OrderGroupPlacedIntegrationEvent>, OnOrderGroupPlacedHandler>();
        services.AddScoped<IIntegrationEventHandler<OrderConfirmedIntegrationEvent>, OnOrderConfirmedHandler>();
        services.AddScoped<IIntegrationEventHandler<OrderShippedIntegrationEvent>, OnOrderShippedHandler>();
        services.AddScoped<IIntegrationEventHandler<OrderCancelledIntegrationEvent>, OnOrderCancelledHandler>();
        services.AddScoped<IIntegrationEventHandler<ReturnRequestedIntegrationEvent>, OnReturnRequestedHandler>();
        services.AddScoped<IIntegrationEventHandler<ReturnApprovedIntegrationEvent>, OnReturnApprovedHandler>();
        services.AddScoped<IIntegrationEventHandler<ReturnRejectedIntegrationEvent>, OnReturnRejectedHandler>();

        services.AddScoped<IIntegrationEventHandler<PaymentFailedIntegrationEvent>, OnPaymentFailedHandler>();
        services.AddScoped<IIntegrationEventHandler<RefundIssuedIntegrationEvent>, OnRefundIssuedHandler>();
        services.AddScoped<IIntegrationEventHandler<ReconciliationDiscrepancyFoundIntegrationEvent>, OnReconciliationDiscrepancyFoundHandler>();
        services.AddScoped<IIntegrationEventHandler<PayoutSentIntegrationEvent>, OnPayoutSentHandler>();
        services.AddScoped<IIntegrationEventHandler<PayoutFailedIntegrationEvent>, OnPayoutFailedHandler>();

        services.AddScoped<IIntegrationEventHandler<StockLowIntegrationEvent>, OnStockLowHandler>();

        services.AddScoped<IIntegrationEventHandler<ReviewSubmittedIntegrationEvent>, OnReviewSubmittedHandler>();
        services.AddScoped<IIntegrationEventHandler<ReviewRejectedIntegrationEvent>, OnReviewRejectedHandler>();

        services.AddScoped<IIntegrationEventHandler<AdWalletLowIntegrationEvent>, OnAdWalletLowHandler>();
        services.AddScoped<IIntegrationEventHandler<CampaignBudgetExhaustedIntegrationEvent>, OnCampaignBudgetExhaustedHandler>();
        services.AddScoped<IIntegrationEventHandler<CouponExhaustedIntegrationEvent>, OnCouponExhaustedHandler>();

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<NotificationsDbContext>(
            queueName: IdentityQueueName,
            consumerModule: ModuleName,
            schema: NotificationsDbContext.SchemaName,
            publisherModule: "identity",
            routingKeys:
            [
                NotificationEventTypes.UserRegistered,
                NotificationEventTypes.EmailVerified,
                NotificationEventTypes.SecurityIncidentRaised,
                NotificationEventTypes.UserDeletionRequested,
                NotificationEventTypes.UserAnonymized,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<NotificationsDbContext>(
            queueName: VendorsQueueName,
            consumerModule: ModuleName,
            schema: NotificationsDbContext.SchemaName,
            publisherModule: "vendors",
            routingKeys:
            [
                VendorEventTypes.VendorApplicationSubmitted,
                VendorEventTypes.VendorApproved,
                VendorEventTypes.VendorRejected,
                VendorEventTypes.VendorSuspended,
                VendorEventTypes.VendorTierChanged,
                VendorEventTypes.VendorPlanChanged,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<NotificationsDbContext>(
            queueName: OrderingQueueName,
            consumerModule: ModuleName,
            schema: NotificationsDbContext.SchemaName,
            publisherModule: "ordering",
            routingKeys:
            [
                OrderingEventTypes.OrderGroupPlaced,
                OrderingEventTypes.OrderConfirmed,
                OrderingEventTypes.OrderShipped,
                OrderingEventTypes.OrderCancelled,
                OrderingEventTypes.ReturnRequested,
                OrderingEventTypes.ReturnApproved,
                OrderingEventTypes.ReturnRejected,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<NotificationsDbContext>(
            queueName: PaymentsQueueName,
            consumerModule: ModuleName,
            schema: NotificationsDbContext.SchemaName,
            publisherModule: "payments",
            routingKeys:
            [
                PaymentsEventTypes.PaymentFailed,
                PaymentsEventTypes.RefundIssued,
                PaymentsEventTypes.ReconciliationDiscrepancyFound,
                PaymentsEventTypes.PayoutSent,
                PaymentsEventTypes.PayoutFailed,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<NotificationsDbContext>(
            queueName: InventoryQueueName,
            consumerModule: ModuleName,
            schema: NotificationsDbContext.SchemaName,
            publisherModule: "inventory",
            routingKeys:
            [
                InventoryEventTypes.StockLow,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<NotificationsDbContext>(
            queueName: ReviewsQueueName,
            consumerModule: ModuleName,
            schema: NotificationsDbContext.SchemaName,
            publisherModule: "reviews",
            routingKeys:
            [
                ReviewEventTypes.ReviewSubmitted,
                ReviewEventTypes.ReviewRejected,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<NotificationsDbContext>(
            queueName: AdsQueueName,
            consumerModule: ModuleName,
            schema: NotificationsDbContext.SchemaName,
            publisherModule: "ads",
            routingKeys:
            [
                AdsEventTypes.AdWalletLow,
                AdsEventTypes.CampaignBudgetExhausted,
            ]));

        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<NotificationsDbContext>(
            queueName: PricingQueueName,
            consumerModule: ModuleName,
            schema: NotificationsDbContext.SchemaName,
            publisherModule: "pricing",
            routingKeys:
            [
                PricingEventTypes.CouponExhausted,
            ]));

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterNotificationsConsumedEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<UserRegisteredIntegrationEvent>(NotificationEventTypes.UserRegistered, version: 1);
        registry.Register<EmailVerifiedIntegrationEvent>(NotificationEventTypes.EmailVerified, version: 1);
        registry.Register<SecurityIncidentRaisedIntegrationEvent>(NotificationEventTypes.SecurityIncidentRaised, version: 1);
        registry.Register<UserDeletionRequestedIntegrationEvent>(NotificationEventTypes.UserDeletionRequested, version: 1);
        registry.Register<UserAnonymizedIntegrationEvent>(NotificationEventTypes.UserAnonymized, version: 1);

        registry.Register<VendorApplicationSubmittedIntegrationEvent>(VendorEventTypes.VendorApplicationSubmitted, version: 1);
        registry.Register<VendorApprovedIntegrationEvent>(VendorEventTypes.VendorApproved, version: 1);
        registry.Register<VendorRejectedIntegrationEvent>(VendorEventTypes.VendorRejected, version: 1);
        registry.Register<VendorSuspendedIntegrationEvent>(VendorEventTypes.VendorSuspended, version: 1);
        registry.Register<VendorTierChangedIntegrationEvent>(VendorEventTypes.VendorTierChanged, version: 1);
        registry.Register<VendorPlanChangedIntegrationEvent>(VendorEventTypes.VendorPlanChanged, version: 1);

        registry.Register<OrderGroupPlacedIntegrationEvent>(OrderingEventTypes.OrderGroupPlaced, version: 1);
        registry.Register<OrderConfirmedIntegrationEvent>(OrderingEventTypes.OrderConfirmed, version: 1);
        registry.Register<OrderShippedIntegrationEvent>(OrderingEventTypes.OrderShipped, version: 1);
        registry.Register<OrderCancelledIntegrationEvent>(OrderingEventTypes.OrderCancelled, version: 1);
        registry.Register<ReturnRequestedIntegrationEvent>(OrderingEventTypes.ReturnRequested, version: 1);
        registry.Register<ReturnApprovedIntegrationEvent>(OrderingEventTypes.ReturnApproved, version: 1);
        registry.Register<ReturnRejectedIntegrationEvent>(OrderingEventTypes.ReturnRejected, version: 1);

        registry.Register<PaymentFailedIntegrationEvent>(PaymentsEventTypes.PaymentFailed, version: 1);
        registry.Register<RefundIssuedIntegrationEvent>(PaymentsEventTypes.RefundIssued, version: 1);
        registry.Register<ReconciliationDiscrepancyFoundIntegrationEvent>(PaymentsEventTypes.ReconciliationDiscrepancyFound, version: 1);
        registry.Register<PayoutSentIntegrationEvent>(PaymentsEventTypes.PayoutSent, version: 1);
        registry.Register<PayoutFailedIntegrationEvent>(PaymentsEventTypes.PayoutFailed, version: 1);

        registry.Register<StockLowIntegrationEvent>(InventoryEventTypes.StockLow, version: 1);

        registry.Register<ReviewSubmittedIntegrationEvent>(ReviewEventTypes.ReviewSubmitted, version: 1);
        registry.Register<ReviewRejectedIntegrationEvent>(ReviewEventTypes.ReviewRejected, version: 1);

        registry.Register<AdWalletLowIntegrationEvent>(AdsEventTypes.AdWalletLow, version: 1);
        registry.Register<CampaignBudgetExhaustedIntegrationEvent>(AdsEventTypes.CampaignBudgetExhausted, version: 1);
        registry.Register<CouponExhaustedIntegrationEvent>(PricingEventTypes.CouponExhausted, version: 1);

        return registry;
    }
}
