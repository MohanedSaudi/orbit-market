using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.UserProfiles.Events;

namespace Orbit.Modules.Identity.Application.UserProfiles.DomainEventHandlers;

internal sealed class EmailVerifiedDomainEventHandler(
    IIdentityOutbox outbox) : INotificationHandler<DomainEventNotification<EmailVerifiedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<EmailVerifiedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        EmailVerifiedDomainEvent domainEvent = notification.DomainEvent;
        EmailVerifiedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.UserId.Value,
            domainEvent.Email);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            IdentityEventTypes.EmailVerified,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.UserId.Value.ToString("D"),
            aggregateVersion: 0L,
            integrationEvent,
            cancellationToken);
    }
}
