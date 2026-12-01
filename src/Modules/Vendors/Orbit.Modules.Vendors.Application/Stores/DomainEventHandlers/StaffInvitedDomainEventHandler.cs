using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Domain.Stores.Events;

namespace Orbit.Modules.Vendors.Application.Stores.DomainEventHandlers;

internal sealed class StaffInvitedDomainEventHandler(
    IVendorsOutbox outbox) : INotificationHandler<DomainEventNotification<StaffInvitedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<StaffInvitedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        StaffInvitedDomainEvent domainEvent = notification.DomainEvent;
        StaffInvitedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.StoreId.Value,
            domainEvent.InvitedUserId,
            domainEvent.Email,
            domainEvent.RoleName);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            VendorEventTypes.StaffInvited,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.StoreId.Value.ToString("D"),
            aggregateVersion: domainEvent.OccurredAt.ToUnixTimeMilliseconds(),
            integrationEvent,
            cancellationToken);
    }
}
