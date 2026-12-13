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
/// Releases reserved stock (or restocks committed units) for a cancelled sub-order inside the consumer host's
/// single EF Core transaction (<c>ADR-0019</c>).
/// </summary>
internal sealed class OnOrderCancelledHandler(
    IReservationRepository reservationRepository,
    IStockItemRepository stockItemRepository,
    IAtomicStockUpdater atomicStockUpdater,
    TimeProvider timeProvider,
    ILogger<OnOrderCancelledHandler> logger) : IIntegrationEventHandler<OrderCancelledIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<OrderCancelledIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        OrderCancelledIntegrationEvent message = context.Message;
        using Activity? activity = InventoryTelemetry.ActivitySource.StartActivity("inventory.on_order_cancelled");
        activity?.SetTag("orbit.inventory.event_id", context.EventId);
        activity?.SetTag("orbit.inventory.order_group_id", message.OrderGroupId);
        activity?.SetTag("orbit.inventory.sub_order_id", message.SubOrderId);
        activity?.SetTag("orbit.inventory.store_id", message.StoreId);

        if (message.OrderGroupId == Guid.Empty || message.SubOrderId == Guid.Empty || message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException(
                "OrderCancelled event has an empty OrderGroupId, SubOrderId, or StoreId.");
        }

        Reservation? reservation = await reservationRepository
            .GetByOrderGroupIdAsync(message.OrderGroupId, cancellationToken)
            .ConfigureAwait(false);
        if (reservation is null || reservation.Status is ReservationStatus.Released or ReservationStatus.Expired)
        {
            InventoryTelemetry.OrderEventsProcessed.Add(
                1,
                new KeyValuePair<string, object?>("event_type", OrderingEventTypes.OrderCancelled),
                new KeyValuePair<string, object?>("outcome", "noop"));
            return;
        }

        SkuId[] skuIds = [.. reservation.Lines.Select(static l => l.SkuId).Distinct()];
        IReadOnlyList<StockItem> stockItems = await stockItemRepository
            .GetBySkuIdsAsync(skuIds, cancellationToken)
            .ConfigureAwait(false);
        Dictionary<StockItemId, StockItem> byId = stockItems.ToDictionary(static s => s.Id);

        List<(ReservationLine Line, StockItem Item)> storeLines = [];
        foreach (ReservationLine line in reservation.Lines)
        {
            if (byId.TryGetValue(line.StockItemId, out StockItem? item) && item.StoreId == message.StoreId)
            {
                storeLines.Add((line, item));
            }
        }

        if (storeLines.Count == 0)
        {
            InventoryTelemetry.OrderEventsProcessed.Add(
                1,
                new KeyValuePair<string, object?>("event_type", OrderingEventTypes.OrderCancelled),
                new KeyValuePair<string, object?>("outcome", "no_store_lines"));
            return;
        }

        string reference = BuildReference(message.SubOrderId, message.Reason);

        if (reservation.Status == ReservationStatus.Active)
        {
            await ReleaseActiveLinesAsync(reservation, storeLines, message, reference, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (reservation.Status == ReservationStatus.Committed)
        {
            RestockCommittedLines(reservation, storeLines, message, reference);
        }
    }

    private async Task ReleaseActiveLinesAsync(
        Reservation reservation,
        List<(ReservationLine Line, StockItem Item)> storeLines,
        OrderCancelledIntegrationEvent message,
        string reference,
        CancellationToken cancellationToken)
    {
        List<AtomicStockItemLine> atomicLines =
        [
            .. storeLines.Select(x => new AtomicStockItemLine(
                x.Line.StockItemId,
                x.Line.SkuId,
                x.Line.Quantity,
                x.Line.FlashSaleRuleId,
                x.Line.FlashSaleBucketId,
                reservation.BuyerId)),
        ];

        Result releaseSql = await atomicStockUpdater
            .TryReleaseAsync(atomicLines, cancellationToken)
            .ConfigureAwait(false);
        if (releaseSql.IsFailure)
        {
            throw new InvalidOperationException(
                $"Failed to release reserved stock for OrderGroup '{message.OrderGroupId}', SubOrder '{message.SubOrderId}': {releaseSql.Error.Code} ({releaseSql.Error.Description}).");
        }

        string action;
        if (storeLines.Count == reservation.Lines.Count)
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
            StockItemId[] releasedIds = [.. storeLines.Select(static x => x.Line.StockItemId)];
            Result partial = reservation.ReleaseLines(releasedIds);
            if (partial.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Failed to remove released store lines from Reservation '{reservation.Id.Value}': {partial.Error.Code}.");
            }

            action = "store_lines_released";
        }

        InventoryTelemetry.OrderEventsProcessed.Add(
            1,
            new KeyValuePair<string, object?>("event_type", OrderingEventTypes.OrderCancelled),
            new KeyValuePair<string, object?>("outcome", action));
        InventoryTelemetry.OrderCancelledProcessed(
            logger,
            message.SubOrderId,
            message.OrderGroupId,
            message.StoreId,
            action,
            storeLines.Count);
    }

    private void RestockCommittedLines(
        Reservation reservation,
        List<(ReservationLine Line, StockItem Item)> storeLines,
        OrderCancelledIntegrationEvent message,
        string reference)
    {
        foreach ((ReservationLine line, StockItem item) in storeLines.OrderBy(static x => x.Line.SkuId))
        {
            Result<StockAdjustment> adjustResult = item.Adjust(
                line.Quantity.Value,
                AdjustmentReason.Restock,
                reference,
                actorUserId: null,
                timeProvider);
            if (adjustResult.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Failed to restock StockItem '{item.Id.Value}' for cancelled SubOrder '{message.SubOrderId}': {adjustResult.Error.Code}.");
            }

            InventoryTelemetry.StockAdjustments.Add(1);
        }

        StockItemId[] restockedIds = [.. storeLines.Select(static x => x.Line.StockItemId)];
        Result removed = reservation.RemoveCommittedLines(restockedIds);
        if (removed.IsFailure)
        {
            throw new InvalidOperationException(
                $"Failed to remove restocked store lines from committed Reservation '{reservation.Id.Value}': {removed.Error.Code}.");
        }

        InventoryTelemetry.OrderEventsProcessed.Add(
            1,
            new KeyValuePair<string, object?>("event_type", OrderingEventTypes.OrderCancelled),
            new KeyValuePair<string, object?>("outcome", "committed_restocked"));
        InventoryTelemetry.OrderCancelledProcessed(
            logger,
            message.SubOrderId,
            message.OrderGroupId,
            message.StoreId,
            "committed_restocked",
            storeLines.Count);
    }

    private static string BuildReference(Guid subOrderId, string? reason)
    {
        string trimmed = string.IsNullOrWhiteSpace(reason) ? "Order cancelled" : reason.Trim();
        string formatted = $"OrderCancelled:{subOrderId:D}: {trimmed}";
        return formatted.Length <= Reservation.MaxReleaseReasonLength
            ? formatted
            : formatted[..Reservation.MaxReleaseReasonLength];
    }
}
