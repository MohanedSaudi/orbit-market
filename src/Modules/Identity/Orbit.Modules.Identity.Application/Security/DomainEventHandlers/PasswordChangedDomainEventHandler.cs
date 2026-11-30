using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.UserProfiles;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.Security.Events;

namespace Orbit.Modules.Identity.Application.Security.DomainEventHandlers;

internal sealed class PasswordChangedDomainEventHandler(
    IIdentityOutbox outbox) : INotificationHandler<DomainEventNotification<PasswordChangedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<PasswordChangedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        PasswordChangedDomainEvent domainEvent = notification.DomainEvent;
        PasswordChangedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.UserId.Value,
            domainEvent.IpAddress);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            IdentityEventTypes.PasswordChanged,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.UserId.Value.ToString("D"),
            aggregateVersion: 0L,
            integrationEvent,
            cancellationToken);
    }
}
