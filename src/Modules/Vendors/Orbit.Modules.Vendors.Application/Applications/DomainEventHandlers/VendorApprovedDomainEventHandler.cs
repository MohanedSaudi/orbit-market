using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Domain.Applications.Events;

namespace Orbit.Modules.Vendors.Application.Applications.DomainEventHandlers;

internal sealed class VendorApprovedDomainEventHandler(
    IVendorsOutbox outbox) : INotificationHandler<DomainEventNotification<VendorApprovedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<VendorApprovedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        VendorApprovedDomainEvent domainEvent = notification.DomainEvent;
        VendorApprovedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.StoreId.Value,
            domainEvent.OwnerUserId,
            domainEvent.ApplicationId.Value,
            domainEvent.StoreName);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            VendorEventTypes.VendorApproved,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.StoreId.Value.ToString("D"),
            aggregateVersion: 1L,
            integrationEvent,
            cancellationToken);
    }
}
