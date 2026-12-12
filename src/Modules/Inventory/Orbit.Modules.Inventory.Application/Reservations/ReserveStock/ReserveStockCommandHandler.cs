using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Domain.Reservations;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Application.Reservations.ReserveStock;

internal sealed class ReserveStockCommandHandler(
    IReservationRepository reservationRepository,
    IAtomicStockUpdater atomicStockUpdater,
    IInventoryOutbox outbox,
    TimeProvider timeProvider,
    ILogger<ReserveStockCommandHandler> logger)
    : ICommandHandler<ReserveStockCommand, ReserveStockResultDto>
{
    public async Task<Result<ReserveStockResultDto>> HandleAsync(
        ReserveStockCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = InventoryTelemetry.ActivitySource.StartActivity("inventory.reserve_stock");
        activity?.SetTag("orbit.inventory.order_group_id", request.OrderGroupId);
        activity?.SetTag("orbit.inventory.line_count", request.Lines.Count);

        Reservation? existing = await reservationRepository
            .GetByOrderGroupIdAsync(request.OrderGroupId, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            InventoryTelemetry.ReservationAttempts.Add(1, new KeyValuePair<string, object?>("outcome", "conflict"));
            return Result.Failure<ReserveStockResultDto>(ReservationErrors.AlreadyExists);
        }

        List<AtomicStockLineRequest> atomicLines = new(request.Lines.Count);
        foreach (ReserveStockLineRequestDto line in request.Lines)
        {
            Result<Quantity> qtyResult = Quantity.CreatePositive(line.Quantity);
            if (qtyResult.IsFailure)
            {
                return Result.Failure<ReserveStockResultDto>(ReservationErrors.InvalidQuantity);
            }

            atomicLines.Add(new AtomicStockLineRequest(SkuId.From(line.SkuId), qtyResult.Value));
        }

        AtomicReserveResult reserveResult = await atomicStockUpdater
            .TryReserveAsync(request.BuyerId, atomicLines, cancellationToken)
            .ConfigureAwait(false);

        if (!reserveResult.Succeeded)
        {
            Error error = reserveResult.Error ?? StockErrors.InsufficientStock;
            Guid failedSkuId = reserveResult.FailedSkuId?.Value ?? Guid.Empty;
            DateTimeOffset now = timeProvider.GetUtcNow();
            Guid eventId = StronglyTypedId.NewGuid(timeProvider);

            StockReservationFailedIntegrationEvent failedEvent = new(
                eventId,
                now,
                request.OrderGroupId,
                failedSkuId,
                reserveResult.RequestedQuantity,
                reserveResult.AvailableQuantity,
                error.Code);

            await outbox.EnqueueAsync(
                eventId,
                InventoryEventTypes.StockReservationFailed,
                version: 1,
                now,
                request.OrderGroupId.ToString("D"),
                aggregateVersion: now.ToUnixTimeMilliseconds(),
                failedEvent,
                cancellationToken).ConfigureAwait(false);

            InventoryTelemetry.ReservationAttempts.Add(1, new KeyValuePair<string, object?>("outcome", "failed"));
            InventoryTelemetry.StockReservationFailed(
                logger,
                request.OrderGroupId,
                failedSkuId,
                error.Code,
                reserveResult.RequestedQuantity,
                reserveResult.AvailableQuantity);

            return Result.Success(new ReserveStockResultDto(
                Succeeded: false,
                ReservationId: null,
                ExpiresAt: null,
                ErrorCode: error.Code,
                ErrorDescription: error.Description,
                FailedSkuId: failedSkuId == Guid.Empty ? null : failedSkuId));
        }

        List<ReservationLineSpec> reservationLines =
        [
            .. reserveResult.ReservedItems.Select(static s => new ReservationLineSpec(
                s.StockItemId,
                s.SkuId,
                Quantity.CreatePositive(s.QuantityReserved).Value,
                s.FlashSaleRuleId,
                s.FlashSaleBucketId)),
        ];

        Result<Reservation> created = Reservation.CreateFromSpecs(
            request.OrderGroupId,
            request.BuyerId,
            reservationLines,
            timeProvider);

        if (created.IsFailure)
        {
            return Result.Failure<ReserveStockResultDto>(created.Error);
        }

        Reservation reservation = created.Value;
        reservationRepository.Add(reservation);

        DateTimeOffset occurredAt = timeProvider.GetUtcNow();
        foreach (ReservedStockItemSnapshot snapshot in reserveResult.ReservedItems)
        {
            if (!snapshot.CrossedLowStockThreshold)
            {
                continue;
            }

            Guid lowEventId = StronglyTypedId.NewGuid(timeProvider);
            StockLowIntegrationEvent lowEvent = new(
                lowEventId,
                occurredAt,
                snapshot.StockItemId.Value,
                snapshot.StoreId,
                snapshot.SkuId.Value,
                snapshot.AvailableAfter,
                snapshot.LowStockThreshold);

            await outbox.EnqueueAsync(
                lowEventId,
                InventoryEventTypes.StockLow,
                version: 1,
                occurredAt,
                snapshot.StockItemId.Value.ToString("D"),
                aggregateVersion: occurredAt.ToUnixTimeMilliseconds(),
                lowEvent,
                cancellationToken).ConfigureAwait(false);

            InventoryTelemetry.StockLowAlerts.Add(1);
            InventoryTelemetry.StockLowAlertRaised(
                logger,
                snapshot.StockItemId.Value,
                snapshot.StoreId,
                snapshot.SkuId.Value,
                snapshot.AvailableAfter,
                snapshot.LowStockThreshold);
        }

        InventoryTelemetry.ReservationAttempts.Add(1, new KeyValuePair<string, object?>("outcome", "succeeded"));
        InventoryTelemetry.StockReserved(
            logger,
            reservation.OrderGroupId,
            reservation.Id.Value,
            reservation.Lines.Count,
            reservation.ExpiresAt);

        return Result.Success(new ReserveStockResultDto(
            Succeeded: true,
            ReservationId: reservation.Id.Value,
            ExpiresAt: reservation.ExpiresAt,
            ErrorCode: null,
            ErrorDescription: null,
            FailedSkuId: null));
    }
}
