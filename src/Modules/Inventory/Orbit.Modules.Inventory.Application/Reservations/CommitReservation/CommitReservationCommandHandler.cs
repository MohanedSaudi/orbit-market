using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Domain.Reservations;

namespace Orbit.Modules.Inventory.Application.Reservations.CommitReservation;

internal sealed class CommitReservationCommandHandler(
    IReservationRepository reservationRepository,
    IAtomicStockUpdater atomicStockUpdater,
    TimeProvider timeProvider,
    ILogger<CommitReservationCommandHandler> logger) : ICommandHandler<CommitReservationCommand>
{
    public async Task<Result> HandleAsync(
        CommitReservationCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = InventoryTelemetry.ActivitySource.StartActivity("inventory.commit_reservation");
        activity?.SetTag("orbit.inventory.reservation_id", request.ReservationId);

        Reservation? reservation = await reservationRepository
            .GetByIdAsync(ReservationId.From(request.ReservationId), cancellationToken)
            .ConfigureAwait(false);

        if (reservation is null)
        {
            return ReservationErrors.ReservationNotFound;
        }

        Result commitState = reservation.Commit(timeProvider);
        if (commitState.IsFailure)
        {
            return commitState;
        }

        List<AtomicStockItemLine> lines =
        [
            .. reservation.Lines.Select(static l => new AtomicStockItemLine(
                l.StockItemId,
                l.SkuId,
                l.Quantity,
                l.FlashSaleRuleId,
                l.FlashSaleBucketId)),
        ];

        Result stockCommit = await atomicStockUpdater
            .TryCommitAsync(lines, cancellationToken)
            .ConfigureAwait(false);

        if (stockCommit.IsFailure)
        {
            return stockCommit;
        }

        InventoryTelemetry.ReservationsCommitted.Add(1);
        InventoryTelemetry.ReservationCommitted(logger, reservation.Id.Value, reservation.OrderGroupId, lines.Count);
        return Result.Success();
    }
}
