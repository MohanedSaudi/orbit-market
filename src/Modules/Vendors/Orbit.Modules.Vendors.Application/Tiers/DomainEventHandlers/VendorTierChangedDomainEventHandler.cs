using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Domain.Tiers.Events;

namespace Orbit.Modules.Vendors.Application.Tiers.DomainEventHandlers;

internal sealed class VendorTierChangedDomainEventHandler(
    IVendorsOutbox outbox) : INotificationHandler<DomainEventNotification<VendorTierChangedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<VendorTierChangedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        VendorTierChangedDomainEvent domainEvent = notification.DomainEvent;
        VendorTierChangedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.StoreId.Value,
            domainEvent.PreviousTier.ToString(),
            domainEvent.NewTier.ToString(),
            domainEvent.CommissionReductionRate);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            VendorEventTypes.VendorTierChanged,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.StoreId.Value.ToString("D"),
            aggregateVersion: domainEvent.OccurredAt.ToUnixTimeMilliseconds(),
            integrationEvent,
            cancellationToken);
    }
}
