using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Domain.Stores.Events;

namespace Orbit.Modules.Vendors.Application.Stores.DomainEventHandlers;

internal sealed class VendorReinstatedDomainEventHandler(
    IVendorsOutbox outbox) : INotificationHandler<DomainEventNotification<VendorReinstatedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<VendorReinstatedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        VendorReinstatedDomainEvent domainEvent = notification.DomainEvent;
        VendorReinstatedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.StoreId.Value);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            VendorEventTypes.VendorReinstated,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.StoreId.Value.ToString("D"),
            aggregateVersion: domainEvent.OccurredAt.ToUnixTimeMilliseconds(),
            integrationEvent,
            cancellationToken);
    }
}
