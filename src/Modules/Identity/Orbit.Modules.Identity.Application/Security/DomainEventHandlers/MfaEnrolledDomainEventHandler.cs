using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.UserProfiles;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.Security.Events;

namespace Orbit.Modules.Identity.Application.Security.DomainEventHandlers;

internal sealed class MfaEnrolledDomainEventHandler(
    IIdentityOutbox outbox) : INotificationHandler<DomainEventNotification<MfaEnrolledDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<MfaEnrolledDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        MfaEnrolledDomainEvent domainEvent = notification.DomainEvent;
        MfaEnrolledIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.UserId.Value,
            domainEvent.FactorType);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            IdentityEventTypes.MfaEnrolled,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.UserId.Value.ToString("D"),
            aggregateVersion: 0L,
            integrationEvent,
            cancellationToken);
    }
}
