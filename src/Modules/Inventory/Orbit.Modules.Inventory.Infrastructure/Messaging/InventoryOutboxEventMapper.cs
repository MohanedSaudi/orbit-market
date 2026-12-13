using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Domain.Reservations.Events;
using Orbit.Modules.Inventory.Domain.Returns.Events;
using Orbit.Modules.Inventory.Domain.StockItems.Events;

namespace Orbit.Modules.Inventory.Infrastructure.Messaging;

internal sealed class InventoryOutboxEventMapper : IOutboxEventMapper
{
    public OutboxEventDescriptor? Map(IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);

        return domainEvent switch
        {
            StockAdjustedDomainEvent e => OutboxEventDescriptor.Create(
                InventoryEventTypes.StockAdjusted,
                new StockAdjustedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.StockItemId.Value,
                    e.StoreId,
                    e.SkuId.Value,
                    e.Delta,
                    e.OnHandAfter,
                    e.AvailableAfter,
                    e.Reason.ToString()),
                e.Version),

            StockLowDomainEvent e => OutboxEventDescriptor.Create(
                InventoryEventTypes.StockLow,
                new StockLowIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.StockItemId.Value,
                    e.StoreId,
                    e.SkuId.Value,
                    e.Available,
                    e.Threshold),
                e.Version),

            StockReservedDomainEvent e => OutboxEventDescriptor.Create(
                InventoryEventTypes.StockReserved,
                new StockReservedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ReservationId.Value,
                    e.OrderGroupId,
                    e.ExpiresAt,
                    [.. e.Lines.Select(static l => new ReservedSkuQuantity(
                        l.StockItemId.Value,
                        l.SkuId.Value,
                        l.Quantity))]),
                e.Version),

            StockReservationFailedDomainEvent e => OutboxEventDescriptor.Create(
                InventoryEventTypes.StockReservationFailed,
                new StockReservationFailedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.OrderGroupId,
                    e.FailedSkuId.Value,
                    e.RequestedQuantity,
                    e.AvailableQuantity,
                    e.ReasonCode),
                e.Version),

            ReservationCommittedDomainEvent e => OutboxEventDescriptor.Create(
                InventoryEventTypes.ReservationCommitted,
                new ReservationCommittedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ReservationId.Value,
                    e.OrderGroupId),
                e.Version),

            ReservationReleasedDomainEvent e => OutboxEventDescriptor.Create(
                InventoryEventTypes.ReservationReleased,
                new ReservationReleasedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ReservationId.Value,
                    e.OrderGroupId,
                    e.Reason),
                e.Version),

            ReservationExpiredDomainEvent e => OutboxEventDescriptor.Create(
                InventoryEventTypes.ReservationExpired,
                new ReservationExpiredIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ReservationId.Value,
                    e.OrderGroupId),
                e.Version),

            ItemRestockedDomainEvent e => OutboxEventDescriptor.Create(
                InventoryEventTypes.ItemRestocked,
                new ItemRestockedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.InspectionResultId.Value,
                    e.SubOrderId,
                    e.ShipmentId,
                    e.StoreId,
                    e.StockItemId.Value,
                    e.SkuId.Value,
                    e.Quantity,
                    e.OnHandAfter,
                    e.AvailableAfter),
                e.Version),

            ItemMarkedDamagedDomainEvent e => OutboxEventDescriptor.Create(
                InventoryEventTypes.ItemMarkedDamaged,
                new ItemMarkedDamagedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.InspectionResultId.Value,
                    e.DamagedStockEntryId.Value,
                    e.SubOrderId,
                    e.ShipmentId,
                    e.StoreId,
                    e.StockItemId.Value,
                    e.SkuId.Value,
                    e.Quantity,
                    e.Notes),
                e.Version),

            _ => null,
        };
    }
}
