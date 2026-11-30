using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.UserProfiles;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.Security.Events;

namespace Orbit.Modules.Identity.Application.Security.DomainEventHandlers;

internal sealed class AccountLockedDomainEventHandler(
    IIdentityOutbox outbox) : INotificationHandler<DomainEventNotification<AccountLockedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<AccountLockedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        AccountLockedDomainEvent domainEvent = notification.DomainEvent;
        AccountLockedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.UserId.Value,
            domainEvent.Reason,
            domainEvent.IpAddress);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            IdentityEventTypes.AccountLocked,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.UserId.Value.ToString("D"),
            aggregateVersion: 0L,
            integrationEvent,
            cancellationToken);
    }
}
