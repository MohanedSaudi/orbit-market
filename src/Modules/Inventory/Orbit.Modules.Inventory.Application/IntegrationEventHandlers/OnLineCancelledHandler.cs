using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Domain.Reservations;
using Orbit.Modules.Inventory.Domain.StockItems;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;

namespace Orbit.Modules.Inventory.Application.IntegrationEventHandlers;

/// <summary>
/// Releases reserved stock (or restocks committed units) for a single cancelled order line inside the consumer
/// host's single EF Core transaction (<c>ADR-0019</c>), leaving sibling reservation lines intact.
/// </summary>
internal sealed class OnLineCancelledHandler(
    IReservationRepository reservationRepository,
    IStockItemRepository stockItemRepository,
    IAtomicStockUpdater atomicStockUpdater,
    TimeProvider timeProvider,
    ILogger<OnLineCancelledHandler> logger) : IIntegrationEventHandler<LineCancelledIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<LineCancelledIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        LineCancelledIntegrationEvent message = context.Message;
        using Activity? activity = InventoryTelemetry.ActivitySource.StartActivity("inventory.on_line_cancelled");
        activity?.SetTag("orbit.inventory.event_id", context.EventId);
        activity?.SetTag("orbit.inventory.order_group_id", message.OrderGroupId);
        activity?.SetTag("orbit.inventory.sub_order_id", message.SubOrderId);
        activity?.SetTag("orbit.inventory.order_line_id", message.OrderLineId);
        activity?.SetTag("orbit.inventory.store_id", message.StoreId);
        activity?.SetTag("orbit.inventory.sku_id", message.SkuId);

        if (message.OrderGroupId == Guid.Empty
            || message.SubOrderId == Guid.Empty
            || message.OrderLineId == Guid.Empty
            || message.StoreId == Guid.Empty
            || message.SkuId == Guid.Empty
            || message.Quantity <= 0)
        {
            throw new NonRetryableIntegrationEventException(
                "LineCancelled event has empty identifiers or non-positive Quantity.");
        }

        Reservation? reservation = await reservationRepository
            .GetByOrderGroupIdAsync(message.OrderGroupId, cancellationToken)
            .ConfigureAwait(false);
        if (reservation is null || reservation.Status is ReservationStatus.Released or ReservationStatus.Expired)
        {
            RecordOutcome("noop");
            return;
        }

        SkuId skuId = SkuId.From(message.SkuId);
        ReservationLine? line = reservation.Lines.FirstOrDefault(l => l.SkuId == skuId);
        if (line is null)
        {
            RecordOutcome("line_already_released");
            return;
        }

        if (message.Quantity > line.Quantity.Value)
        {
            throw new NonRetryableIntegrationEventException(
                $"LineCancelled quantity {message.Quantity} exceeds reserved quantity {line.Quantity.Value} for SKU '{message.SkuId}'.");
        }

        IReadOnlyList<StockItem> stockItems = await stockItemRepository
            .GetBySkuIdsAsync([skuId], cancellationToken)
            .ConfigureAwait(false);
        StockItem? item = stockItems.FirstOrDefault(s => s.Id == line.StockItemId);
        if (item is null)
        {
            throw new NonRetryableIntegrationEventException(
                $"StockItem '{line.StockItemId.Value}' for cancelled SKU '{message.SkuId}' was not found.");
        }

        if (item.StoreId != message.StoreId)
        {
            throw new NonRetryableIntegrationEventException(
                $"StockItem '{item.Id.Value}' store '{item.StoreId}' does not match LineCancelled store '{message.StoreId}'.");
        }

        string reference = BuildReference(message.SubOrderId, message.OrderLineId, message.Reason);

        if (reservation.Status == ReservationStatus.Active)
        {
            await ReleaseActiveLineAsync(reservation, line, message, reference, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (reservation.Status == ReservationStatus.Committed)
        {
            RestockCommittedLine(reservation, line, item, message, reference);
        }
    }

    private async Task ReleaseActiveLineAsync(
        Reservation reservation,
        ReservationLine line,
        LineCancelledIntegrationEvent message,
        string reference,
        CancellationToken cancellationToken)
    {
        Quantity releaseQty = Quantity.CreatePositive(message.Quantity).Value;
        AtomicStockItemLine atomicLine = new(
            line.StockItemId,
            line.SkuId,
            releaseQty,
            line.FlashSaleRuleId,
            line.FlashSaleBucketId,
            reservation.BuyerId);

        Result releaseSql = await atomicStockUpdater
            .TryReleaseAsync([atomicLine], cancellationToken)
            .ConfigureAwait(false);
        if (releaseSql.IsFailure)
        {
            throw new InvalidOperationException(
                $"Failed to release reserved stock for OrderGroup '{message.OrderGroupId}', OrderLine '{message.OrderLineId}': {releaseSql.Error.Code} ({releaseSql.Error.Description}).");
        }

        string action;
        if (reservation.Lines.Count == 1)
        {
            Result releaseState = reservation.Release(reference, timeProvider);
            if (releaseState.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Failed to transition Reservation '{reservation.Id.Value}' to Released: {releaseState.Error.Code}.");
            }

            InventoryTelemetry.ReservationsReleased.Add(1);
            action = "reservation_released";
        }
        else
        {
            Result partial = reservation.ReleaseLines([line.StockItemId]);
            if (partial.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Failed to remove released line from Reservation '{reservation.Id.Value}': {partial.Error.Code}.");
            }

            action = "line_released";
        }

        RecordOutcome(action);
        InventoryTelemetry.LineCancelledProcessed(
            logger,
            message.SubOrderId,
            message.OrderLineId,
            message.OrderGroupId,
            message.SkuId,
            action,
            message.Quantity);
    }

    private void RestockCommittedLine(
        Reservation reservation,
        ReservationLine line,
        StockItem item,
        LineCancelledIntegrationEvent message,
        string reference)
    {
        Result<StockAdjustment> adjustResult = item.Adjust(
            message.Quantity,
            AdjustmentReason.Restock,
            reference,
            actorUserId: null,
            timeProvider);
        if (adjustResult.IsFailure)
        {
            throw new InvalidOperationException(
                $"Failed to restock StockItem '{item.Id.Value}' for cancelled OrderLine '{message.OrderLineId}': {adjustResult.Error.Code}.");
        }

        Result removeResult = reservation.RemoveCommittedLines([line.StockItemId]);
        if (removeResult.IsFailure)
        {
            throw new InvalidOperationException(
                $"Failed to remove restocked line from committed Reservation '{reservation.Id.Value}': {removeResult.Error.Code}.");
        }

        InventoryTelemetry.StockAdjustments.Add(1);
        RecordOutcome("committed_line_restocked");
        InventoryTelemetry.LineCancelledProcessed(
            logger,
            message.SubOrderId,
            message.OrderLineId,
            message.OrderGroupId,
            message.SkuId,
            "committed_line_restocked",
            message.Quantity);
    }

    private static string BuildReference(Guid subOrderId, Guid orderLineId, string? reason)
    {
        string trimmed = string.IsNullOrWhiteSpace(reason) ? "Order line cancelled" : reason.Trim();
        string formatted = $"LineCancelled:{subOrderId:D}:{orderLineId:D}: {trimmed}";
        return formatted.Length <= Reservation.MaxReleaseReasonLength
            ? formatted
            : formatted[..Reservation.MaxReleaseReasonLength];
    }

    private static void RecordOutcome(string outcome) =>
        InventoryTelemetry.OrderEventsProcessed.Add(
            1,
            new KeyValuePair<string, object?>("event_type", OrderingEventTypes.LineCancelled),
            new KeyValuePair<string, object?>("outcome", outcome));
}
