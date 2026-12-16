using System.Globalization;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Notifications.Rendering;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Notifications.Consumers;

internal sealed class OnVendorTierChangedHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<VendorTierChangedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<VendorTierChangedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        VendorTierChangedIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToStoreAsync(
            context.EventId,
            context.EventType,
            msg.StoreId,
            TemplateKeys.VendorTierChanged,
            storeName => new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["storeName"] = storeName,
                ["previousTier"] = msg.PreviousTier,
                ["newTier"] = msg.NewTier,
            },
            cancellationToken);
    }
}

internal sealed class OnVendorPlanChangedHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<VendorPlanChangedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<VendorPlanChangedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        VendorPlanChangedIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToStoreAsync(
            context.EventId,
            context.EventType,
            msg.StoreId,
            TemplateKeys.VendorPlanChanged,
            storeName => new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["storeName"] = storeName,
                ["previousPlan"] = msg.PreviousPlan,
                ["newPlan"] = msg.NewPlan,
            },
            cancellationToken);
    }
}

internal sealed class OnReturnRequestedHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<ReturnRequestedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<ReturnRequestedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ReturnRequestedIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToStoreAsync(
            context.EventId,
            context.EventType,
            msg.StoreId,
            TemplateKeys.ReturnRequested,
            storeName => new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["storeName"] = storeName,
                ["returnRequestId"] = msg.ReturnRequestId.ToString("D"),
                ["subOrderId"] = msg.SubOrderId.ToString("D"),
                ["reason"] = msg.Reason,
            },
            cancellationToken);
    }
}

internal sealed class OnReturnApprovedHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<ReturnApprovedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<ReturnApprovedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ReturnApprovedIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToUserAsync(
            context.EventId,
            context.EventType,
            msg.BuyerId,
            knownEmail: null,
            TemplateKeys.ReturnApproved,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["returnRequestId"] = msg.ReturnRequestId.ToString("D"),
                ["subOrderId"] = msg.SubOrderId.ToString("D"),
            },
            cancellationToken);
    }
}

internal sealed class OnReturnRejectedHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<ReturnRejectedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<ReturnRejectedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ReturnRejectedIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToUserAsync(
            context.EventId,
            context.EventType,
            msg.BuyerId,
            knownEmail: null,
            TemplateKeys.ReturnRejected,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["returnRequestId"] = msg.ReturnRequestId.ToString("D"),
                ["subOrderId"] = msg.SubOrderId.ToString("D"),
                ["reason"] = msg.RejectionReason,
            },
            cancellationToken);
    }
}

internal sealed class OnReviewSubmittedHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<ReviewSubmittedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<ReviewSubmittedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ReviewSubmittedIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToStoreAsync(
            context.EventId,
            context.EventType,
            msg.StoreId,
            TemplateKeys.ReviewSubmitted,
            storeName => new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["storeName"] = storeName,
                ["reviewId"] = msg.ReviewId.ToString("D"),
                ["rating"] = msg.Rating.ToString(CultureInfo.InvariantCulture),
            },
            cancellationToken);
    }
}

internal sealed class OnReviewRejectedHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<ReviewRejectedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<ReviewRejectedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ReviewRejectedIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToUserAsync(
            context.EventId,
            context.EventType,
            msg.BuyerId,
            knownEmail: null,
            TemplateKeys.ReviewRejected,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["reviewId"] = msg.ReviewId.ToString("D"),
                ["reason"] = msg.Reason,
            },
            cancellationToken);
    }
}

internal sealed class OnPayoutSentHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<PayoutSentIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<PayoutSentIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        PayoutSentIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToStoreAsync(
            context.EventId,
            context.EventType,
            msg.VendorId,
            TemplateKeys.PayoutSent,
            storeName => new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["storeName"] = storeName,
                ["amount"] = NotificationConsumerDispatcher.FormatMinorUnits(msg.AmountMinorUnits),
                ["currency"] = msg.CurrencyCode,
                ["reference"] = msg.BankTransferReference,
            },
            cancellationToken);
    }
}

internal sealed class OnPayoutFailedHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<PayoutFailedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<PayoutFailedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        PayoutFailedIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToStoreAsync(
            context.EventId,
            context.EventType,
            msg.VendorId,
            TemplateKeys.PayoutFailed,
            storeName => new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["storeName"] = storeName,
                ["amount"] = NotificationConsumerDispatcher.FormatMinorUnits(msg.AmountMinorUnits),
                ["currency"] = msg.CurrencyCode,
                ["reason"] = msg.FailureReason,
            },
            cancellationToken);
    }
}
