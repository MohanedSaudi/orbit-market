using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Domain.Applications.Events;

namespace Orbit.Modules.Vendors.Application.Applications.DomainEventHandlers;

internal sealed class VendorRejectedDomainEventHandler(
    IVendorsOutbox outbox) : INotificationHandler<DomainEventNotification<VendorRejectedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<VendorRejectedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        VendorRejectedDomainEvent domainEvent = notification.DomainEvent;
        VendorRejectedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.ApplicationId.Value,
            domainEvent.ApplicantUserId,
            domainEvent.Reason);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            VendorEventTypes.VendorRejected,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.ApplicationId.Value.ToString("D"),
            aggregateVersion: 1L,
            integrationEvent,
            cancellationToken);
    }
}
