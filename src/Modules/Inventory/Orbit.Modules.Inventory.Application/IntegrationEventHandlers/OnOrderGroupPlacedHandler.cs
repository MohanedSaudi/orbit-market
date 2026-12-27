using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Domain.Reservations;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;

namespace Orbit.Modules.Inventory.Application.IntegrationEventHandlers;

/// <summary>
/// Commits active stock reservations on <see cref="OrderGroupPlacedIntegrationEvent"/> inside the consumer host's
/// single EF Core transaction (<c>ADR-0019</c>) so paid stock does not expire after the 10-minute TTL.
/// </summary>
internal sealed class OnOrderGroupPlacedHandler(
    IReservationRepository reservationRepository,
    IAtomicStockUpdater atomicStockUpdater,
    TimeProvider timeProvider,
    ILogger<OnOrderGroupPlacedHandler> logger) : IIntegrationEventHandler<OrderGroupPlacedIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<OrderGroupPlacedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        OrderGroupPlacedIntegrationEvent message = context.Message;

        using Activity? activity = InventoryTelemetry.ActivitySource.StartActivity("inventory.on_order_group_placed");
        activity?.SetTag("orbit.inventory.event_id", context.EventId);
        activity?.SetTag("orbit.inventory.order_group_id", message.OrderGroupId);

        if (message.OrderGroupId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("OrderGroupPlaced event has an empty OrderGroupId.");
        }

        List<Reservation> reservations = await ResolveReservationsAsync(message, cancellationToken).ConfigureAwait(false);
        if (reservations.Count == 0)
        {
            RecordOutcome("not_found");
            return;
        }

        foreach (Reservation reservation in reservations)
        {
            if (reservation.Status == ReservationStatus.Committed)
            {
                RecordOutcome("already_committed");
                continue;
            }

            if (reservation.Status is ReservationStatus.Released or ReservationStatus.Expired)
            {
                RecordOutcome(reservation.Status == ReservationStatus.Expired ? "already_expired" : "already_released");
                continue;
            }

            Result commitState = reservation.Commit(timeProvider);
            if (commitState.IsFailure
                && commitState.Error == ReservationErrors.ReservationExpired
                && message.OccurredAt < reservation.ExpiresAt)
            {
                commitState = reservation.Commit(new FixedTimeProvider(message.OccurredAt));
            }

            if (commitState.IsFailure)
            {
                RecordOutcome("expired_before_commit");
                continue;
            }

            List<AtomicStockItemLine> lines =
            [
                .. reservation.Lines.Select(static l => new AtomicStockItemLine(
                    l.StockItemId, l.SkuId, l.Quantity, l.FlashSaleRuleId, l.FlashSaleBucketId)),
            ];

            Result stockCommit = await atomicStockUpdater.TryCommitAsync(lines, cancellationToken).ConfigureAwait(false);
            if (stockCommit.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Failed to commit stock for OrderGroup '{message.OrderGroupId}', Reservation '{reservation.Id.Value}': {stockCommit.Error.Code} ({stockCommit.Error.Description}).");
            }

            InventoryTelemetry.ReservationsCommitted.Add(1);
            RecordOutcome("committed");
            InventoryTelemetry.ReservationCommitted(logger, reservation.Id.Value, reservation.OrderGroupId, lines.Count);
        }
    }

    private async Task<List<Reservation>> ResolveReservationsAsync(
        OrderGroupPlacedIntegrationEvent message,
        CancellationToken cancellationToken)
    {
        List<Reservation> resolved = [];
        HashSet<ReservationId> seen = [];

        foreach (Guid rawId in (message.ReservationIds ?? []).Where(static id => id != Guid.Empty).Distinct())
        {
            Reservation? byId = await reservationRepository.GetByIdAsync(ReservationId.From(rawId), cancellationToken).ConfigureAwait(false);
            if (byId is null)
            {
                continue;
            }

            if (byId.OrderGroupId != message.OrderGroupId)
            {
                throw new NonRetryableIntegrationEventException(
                    $"Reservation '{rawId}' belongs to OrderGroup '{byId.OrderGroupId}', not '{message.OrderGroupId}'.");
            }

            if (seen.Add(byId.Id))
            {
                resolved.Add(byId);
            }
        }

        if (resolved.Count == 0
            && await reservationRepository.GetByOrderGroupIdAsync(message.OrderGroupId, cancellationToken).ConfigureAwait(false) is { } byGroup)
        {
            resolved.Add(byGroup);
        }

        return resolved;
    }

    private static void RecordOutcome(string outcome) =>
        InventoryTelemetry.OrderEventsProcessed.Add(
            1,
            new KeyValuePair<string, object?>("event_type", OrderingEventTypes.OrderGroupPlaced),
            new KeyValuePair<string, object?>("outcome", outcome));

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
