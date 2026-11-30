using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Domain.Applications.Events;

namespace Orbit.Modules.Vendors.Application.Applications.DomainEventHandlers;

internal sealed class VendorApplicationSubmittedDomainEventHandler(
    IVendorsOutbox outbox) : INotificationHandler<DomainEventNotification<VendorApplicationSubmittedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<VendorApplicationSubmittedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        VendorApplicationSubmittedDomainEvent domainEvent = notification.DomainEvent;
        VendorApplicationSubmittedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.ApplicationId.Value,
            domainEvent.ApplicantUserId,
            domainEvent.BusinessName);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            VendorEventTypes.VendorApplicationSubmitted,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.ApplicationId.Value.ToString("D"),
            aggregateVersion: 1L,
            integrationEvent,
            cancellationToken);
    }
}
