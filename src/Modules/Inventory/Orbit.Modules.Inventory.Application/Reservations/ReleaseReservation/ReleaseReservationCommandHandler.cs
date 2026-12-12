using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Domain.Reservations;

namespace Orbit.Modules.Inventory.Application.Reservations.ReleaseReservation;

internal sealed class ReleaseReservationCommandHandler(
    IReservationRepository reservationRepository,
    IAtomicStockUpdater atomicStockUpdater,
    TimeProvider timeProvider,
    ILogger<ReleaseReservationCommandHandler> logger) : ICommandHandler<ReleaseReservationCommand>
{
    public async Task<Result> HandleAsync(
        ReleaseReservationCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = InventoryTelemetry.ActivitySource.StartActivity("inventory.release_reservation");
        activity?.SetTag("orbit.inventory.reservation_id", request.ReservationId);

        Reservation? reservation = await reservationRepository
            .GetByIdAsync(ReservationId.From(request.ReservationId), cancellationToken)
            .ConfigureAwait(false);

        if (reservation is null)
        {
            return ReservationErrors.ReservationNotFound;
        }

        Result releaseState = reservation.Release(request.Reason, timeProvider);
        if (releaseState.IsFailure)
        {
            return releaseState;
        }

        List<AtomicStockItemLine> lines =
        [
            .. reservation.Lines.Select(l => new AtomicStockItemLine(
                l.StockItemId,
                l.SkuId,
                l.Quantity,
                l.FlashSaleRuleId,
                l.FlashSaleBucketId,
                reservation.BuyerId)),
        ];

        Result stockRelease = await atomicStockUpdater
            .TryReleaseAsync(lines, cancellationToken)
            .ConfigureAwait(false);

        if (stockRelease.IsFailure)
        {
            return stockRelease;
        }

        InventoryTelemetry.ReservationsReleased.Add(1);
        InventoryTelemetry.ReservationReleased(
            logger,
            reservation.Id.Value,
            reservation.OrderGroupId,
            lines.Count,
            reservation.ReleaseReason ?? request.Reason);
        return Result.Success();
    }
}
