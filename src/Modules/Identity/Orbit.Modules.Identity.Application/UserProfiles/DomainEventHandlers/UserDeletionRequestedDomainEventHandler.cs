using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.UserProfiles.Events;

namespace Orbit.Modules.Identity.Application.UserProfiles.DomainEventHandlers;

internal sealed class UserDeletionRequestedDomainEventHandler(
    IIdentityOutbox outbox) : INotificationHandler<DomainEventNotification<UserDeletionRequestedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<UserDeletionRequestedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        UserDeletionRequestedDomainEvent domainEvent = notification.DomainEvent;
        UserDeletionRequestedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.UserId.Value,
            domainEvent.GraceEndsAt);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            IdentityEventTypes.UserDeletionRequested,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.UserId.Value.ToString("D"),
            aggregateVersion: 0L,
            integrationEvent,
            cancellationToken);
    }
}
