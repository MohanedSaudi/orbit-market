using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.UserProfiles;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.Roles.Events;

namespace Orbit.Modules.Identity.Application.Roles.DomainEventHandlers;

internal sealed class UserSuspendedDomainEventHandler(
    IIdentityOutbox outbox) : INotificationHandler<DomainEventNotification<UserSuspendedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<UserSuspendedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        UserSuspendedDomainEvent domainEvent = notification.DomainEvent;
        UserSuspendedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.UserId.Value,
            domainEvent.Reason);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            IdentityEventTypes.UserSuspended,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.UserId.Value.ToString("D"),
            aggregateVersion: 0L,
            integrationEvent,
            cancellationToken);
    }
}
