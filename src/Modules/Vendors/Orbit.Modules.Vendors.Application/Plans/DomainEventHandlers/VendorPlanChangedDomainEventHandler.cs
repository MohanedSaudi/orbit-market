using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Domain.Plans.Events;

namespace Orbit.Modules.Vendors.Application.Plans.DomainEventHandlers;

internal sealed class VendorPlanChangedDomainEventHandler(
    IVendorsOutbox outbox) : INotificationHandler<DomainEventNotification<VendorPlanChangedDomainEvent>>
{
    public Task HandleAsync(
        DomainEventNotification<VendorPlanChangedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        VendorPlanChangedDomainEvent domainEvent = notification.DomainEvent;
        VendorPlanChangedIntegrationEvent integrationEvent = new(
            domainEvent.EventId,
            domainEvent.OccurredAt,
            domainEvent.StoreId.Value,
            domainEvent.PreviousPlan.ToString(),
            domainEvent.NewPlan.ToString(),
            domainEvent.CommissionReductionRate);

        return outbox.EnqueueAsync(
            domainEvent.EventId,
            VendorEventTypes.VendorPlanChanged,
            domainEvent.Version,
            domainEvent.OccurredAt,
            domainEvent.StoreId.Value.ToString("D"),
            aggregateVersion: domainEvent.OccurredAt.ToUnixTimeMilliseconds(),
            integrationEvent,
            cancellationToken);
    }
}
