using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Notifications.Rendering;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Notifications.Consumers;

internal sealed class OnVendorApplicationSubmittedHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<VendorApplicationSubmittedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<VendorApplicationSubmittedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        VendorApplicationSubmittedIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToTeamAsync(
            context.EventId,
            context.EventType,
            dispatcher.Routing.ReviewersUserId,
            dispatcher.Routing.ReviewersEmail,
            TemplateKeys.VendorApplicationSubmitted,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["storeName"] = msg.BusinessName,
                ["applicationId"] = msg.ApplicationId.ToString("D"),
            },
            cancellationToken);
    }
}

internal sealed class OnVendorApprovedHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<VendorApprovedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<VendorApprovedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        VendorApprovedIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToUserAsync(
            context.EventId,
            context.EventType,
            msg.OwnerUserId,
            knownEmail: null,
            TemplateKeys.VendorApproved,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["storeName"] = msg.StoreName,
                ["storeId"] = msg.StoreId.ToString("D"),
            },
            cancellationToken);
    }
}

internal sealed class OnVendorRejectedHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<VendorRejectedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<VendorRejectedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        VendorRejectedIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToUserAsync(
            context.EventId,
            context.EventType,
            msg.ApplicantUserId,
            knownEmail: null,
            TemplateKeys.VendorRejected,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["applicationId"] = msg.ApplicationId.ToString("D"),
                ["reason"] = msg.Reason,
            },
            cancellationToken);
    }
}

internal sealed class OnVendorSuspendedHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<VendorSuspendedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<VendorSuspendedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        VendorSuspendedIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToStoreAsync(
            context.EventId,
            context.EventType,
            msg.StoreId,
            TemplateKeys.VendorSuspended,
            storeName => new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["storeName"] = storeName,
                ["reason"] = msg.Reason,
            },
            cancellationToken);
    }
}
