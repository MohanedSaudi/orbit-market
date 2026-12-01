using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Domain.Stores.Events;

namespace Orbit.Modules.Vendors.Application.Stores.DomainEventHandlers;

internal sealed class VendorProfileChangedDomainEventHandler(
    IVendorsOutbox outbox) : INotificationHandler<DomainEventNotification<VendorProfileChangedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<VendorProfileChangedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        VendorProfileChangedDomainEvent domainEvent = notification.DomainEvent;
        VendorProfileChangedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.StoreId.Value,
            domainEvent.Name,
            domainEvent.NameAr);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            VendorEventTypes.VendorProfileChanged,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.StoreId.Value.ToString("D"),
            aggregateVersion: domainEvent.OccurredAt.ToUnixTimeMilliseconds(),
            integrationEvent,
            cancellationToken);
    }
}
