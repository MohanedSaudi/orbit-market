using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.UserProfiles.Events;

namespace Orbit.Modules.Identity.Application.UserProfiles.DomainEventHandlers;

internal sealed class UserAnonymizedDomainEventHandler(
    IIdentityOutbox outbox) : INotificationHandler<DomainEventNotification<UserAnonymizedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<UserAnonymizedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        UserAnonymizedDomainEvent domainEvent = notification.DomainEvent;
        UserAnonymizedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.UserId.Value);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            IdentityEventTypes.UserAnonymized,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.UserId.Value.ToString("D"),
            aggregateVersion: 0L,
            integrationEvent,
            cancellationToken);
    }
}
