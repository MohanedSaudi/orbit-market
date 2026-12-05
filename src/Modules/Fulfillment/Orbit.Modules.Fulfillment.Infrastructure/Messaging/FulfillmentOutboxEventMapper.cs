using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Fulfillment.Domain.Shipments.Events;

namespace Orbit.Modules.Fulfillment.Infrastructure.Messaging;

internal sealed class FulfillmentOutboxEventMapper : IOutboxEventMapper
{
    public OutboxEventDescriptor? Map(IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);

        return domainEvent switch
        {
            ShipmentCreatedDomainEvent e => OutboxEventDescriptor.Create(
                FulfillmentEventTypes.ShipmentCreated,
                new ShipmentCreatedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ShipmentId.Value,
                    e.SubOrderId,
                    e.StoreId,
                    e.TrackingNumber.CarrierCode,
                    e.TrackingNumber.Value),
                e.Version),

            ShipmentInTransitDomainEvent e => OutboxEventDescriptor.Create(
                FulfillmentEventTypes.ShipmentInTransit,
                new ShipmentInTransitIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ShipmentId.Value,
                    e.SubOrderId,
                    e.TrackingNumber.CarrierCode,
                    e.TrackingNumber.Value,
                    e.Location),
                e.Version),

            ShipmentDeliveredDomainEvent e => OutboxEventDescriptor.Create(
                FulfillmentEventTypes.ShipmentDelivered,
                new ShipmentDeliveredIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ShipmentId.Value,
                    e.SubOrderId,
                    e.TrackingNumber.CarrierCode,
                    e.TrackingNumber.Value,
                    e.DeliveredAt),
                e.Version),

            DeliveryFailedDomainEvent e => OutboxEventDescriptor.Create(
                FulfillmentEventTypes.DeliveryFailed,
                new DeliveryFailedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ShipmentId.Value,
                    e.SubOrderId,
                    e.TrackingNumber.CarrierCode,
                    e.TrackingNumber.Value,
                    e.Reason),
                e.Version),

            ReturnShipmentCreatedDomainEvent e => OutboxEventDescriptor.Create(
                FulfillmentEventTypes.ReturnShipmentCreated,
                new ReturnShipmentCreatedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ShipmentId.Value,
                    e.SubOrderId,
                    e.StoreId,
                    e.TrackingNumber.CarrierCode,
                    e.TrackingNumber.Value),
                e.Version),

            ReturnReceivedDomainEvent e => OutboxEventDescriptor.Create(
                FulfillmentEventTypes.ReturnReceived,
                new ReturnReceivedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ShipmentId.Value,
                    e.SubOrderId,
                    e.StoreId,
                    e.ReceivedAt),
                e.Version),

            _ => null,
        };
    }
}
