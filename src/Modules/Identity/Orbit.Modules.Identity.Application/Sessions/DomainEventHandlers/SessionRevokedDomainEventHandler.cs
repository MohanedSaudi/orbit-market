using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.UserProfiles;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.Sessions.Events;

namespace Orbit.Modules.Identity.Application.Sessions.DomainEventHandlers;

internal sealed class SessionRevokedDomainEventHandler(
    IIdentityOutbox outbox) : INotificationHandler<DomainEventNotification<SessionRevokedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<SessionRevokedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        SessionRevokedDomainEvent domainEvent = notification.DomainEvent;
        SessionRevokedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.SessionId.Value,
            domainEvent.UserId.Value,
            domainEvent.KeycloakSessionId,
            domainEvent.Reason);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            IdentityEventTypes.SessionRevoked,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.SessionId.Value.ToString("D"),
            aggregateVersion: 0L,
            integrationEvent,
            cancellationToken);
    }
}
