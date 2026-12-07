using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Notifications.Rendering;

namespace Orbit.Modules.Notifications.Consumers;

internal sealed class OnUserRegisteredHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<UserRegisteredIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<UserRegisteredIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        UserRegisteredIntegrationEvent msg = context.Message;
        string displayName = string.IsNullOrWhiteSpace(msg.Email) ? "Customer" : msg.Email.Split('@')[0];
        string verificationUrl = $"{dispatcher.Routing.VerificationBaseUrl.TrimEnd('/')}?userId={msg.UserId:D}";

        return dispatcher.DispatchToUserAsync(
            context.EventId,
            context.EventType,
            msg.UserId,
            msg.Email,
            TemplateKeys.VerifyEmail,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["name"] = displayName,
                ["verificationUrl"] = verificationUrl,
            },
            cancellationToken,
            bypassEmailOptOut: true);
    }
}

internal sealed class OnEmailVerifiedHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<EmailVerifiedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<EmailVerifiedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        EmailVerifiedIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToUserAsync(
            context.EventId,
            context.EventType,
            msg.UserId,
            msg.Email,
            TemplateKeys.EmailVerified,
            new Dictionary<string, string>(StringComparer.Ordinal) { ["email"] = msg.Email },
            cancellationToken);
    }
}

internal sealed class OnSecurityIncidentRaisedHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<SecurityIncidentRaisedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<SecurityIncidentRaisedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        SecurityIncidentRaisedIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToUserAsync(
            context.EventId,
            context.EventType,
            msg.UserId,
            knownEmail: null,
            TemplateKeys.SecurityIncidentRaised,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["severity"] = msg.Severity,
                ["eventType"] = msg.EventType,
                ["summary"] = msg.Summary,
            },
            cancellationToken,
            bypassEmailOptOut: true);
    }
}

internal sealed class OnUserDeletionRequestedHandler(INotificationPreferenceStore preferenceStore)
    : IIntegrationEventHandler<UserDeletionRequestedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<UserDeletionRequestedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Message.UserId == Guid.Empty
            ? throw new NonRetryableIntegrationEventException("UserDeletionRequested event has an empty UserId.")
            : preferenceStore.DeleteByUserIdAsync(context.Message.UserId, cancellationToken);
    }
}

internal sealed class OnUserAnonymizedHandler(
    INotificationPreferenceStore preferenceStore,
    INotificationPiiEraser? piiEraser = null)
    : IIntegrationEventHandler<UserAnonymizedIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<UserAnonymizedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Message.UserId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("UserAnonymized event has an empty UserId.");
        }

        await preferenceStore.DeleteByUserIdAsync(context.Message.UserId, cancellationToken).ConfigureAwait(false);
        if (piiEraser is not null)
        {
            await piiEraser.EraseByUserIdAsync(context.Message.UserId, cancellationToken).ConfigureAwait(false);
        }
    }
}
