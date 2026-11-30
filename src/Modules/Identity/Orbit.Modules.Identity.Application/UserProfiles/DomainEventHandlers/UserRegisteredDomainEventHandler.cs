using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.UserProfiles.Events;

namespace Orbit.Modules.Identity.Application.UserProfiles.DomainEventHandlers;

internal sealed class UserRegisteredDomainEventHandler(
    IIdentityOutbox outbox) : INotificationHandler<DomainEventNotification<UserRegisteredDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<UserRegisteredDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        UserRegisteredDomainEvent domainEvent = notification.DomainEvent;
        UserRegisteredIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.UserId.Value,
            domainEvent.KeycloakSubjectId,
            domainEvent.Email);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            IdentityEventTypes.UserRegistered,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.UserId.Value.ToString("D"),
            aggregateVersion: 0L,
            integrationEvent,
            cancellationToken);
    }
}
