using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.UserProfiles;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.Security.Events;

namespace Orbit.Modules.Identity.Application.Security.DomainEventHandlers;

internal sealed class SecurityIncidentRaisedDomainEventHandler(
    IIdentityOutbox outbox) : INotificationHandler<DomainEventNotification<SecurityIncidentRaisedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<SecurityIncidentRaisedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        SecurityIncidentRaisedDomainEvent domainEvent = notification.DomainEvent;
        SecurityIncidentRaisedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.IncidentId.Value,
            domainEvent.UserId.Value,
            domainEvent.SessionId?.Value,
            domainEvent.Severity.ToString(),
            domainEvent.EventType,
            domainEvent.Summary);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            IdentityEventTypes.SecurityIncidentRaised,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.IncidentId.Value.ToString("D"),
            aggregateVersion: 0L,
            integrationEvent,
            cancellationToken);
    }
}
