using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Domain.Reservations;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Application.Reservations.ExpireReservations;

internal sealed class ExpireReservationsCommandHandler(
    IExpiredReservationBatchClaimer batchClaimer,
    IAtomicStockUpdater atomicStockUpdater,
    TimeProvider timeProvider,
    ILogger<ExpireReservationsCommandHandler> logger)
    : ICommandHandler<ExpireReservationsCommand, ExpireReservationsResult>
{
    public async Task<Result<ExpireReservationsResult>> HandleAsync(
        ExpireReservationsCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = InventoryTelemetry.ActivitySource.StartActivity("inventory.expire_reservations");
        activity?.SetTag("orbit.inventory.batch_size", request.BatchSize);

        DateTimeOffset now = timeProvider.GetUtcNow();
        IReadOnlyList<Reservation> claimed = await batchClaimer
            .ClaimExpiredBatchAsync(now, request.BatchSize, cancellationToken)
            .ConfigureAwait(false);

        if (claimed.Count == 0)
        {
            activity?.SetTag("orbit.inventory.expired_count", 0);
            return Result.Success(new ExpireReservationsResult(0, 0));
        }

        Dictionary<(StockItemId StockItemId, SkuId SkuId, Domain.FlashSales.FlashSaleRuleId? RuleId, Domain.FlashSales.FlashSaleBucketId? BucketId, Guid? BuyerId), long> aggregatedTotals = [];
        int expiredCount = 0;
        long totalUnitsReleased = 0;

        foreach (Reservation reservation in claimed)
        {
            Result expireResult = reservation.Expire(timeProvider);
            if (expireResult.IsFailure)
            {
                continue;
            }

            expiredCount++;
            foreach (ReservationLine line in reservation.Lines)
            {
                Guid? buyerKey = line.FlashSaleBucketId is not null ? reservation.BuyerId : null;
                var key = (line.StockItemId, line.SkuId, line.FlashSaleRuleId, line.FlashSaleBucketId, buyerKey);
                aggregatedTotals[key] = aggregatedTotals.GetValueOrDefault(key) + line.Quantity.Value;
                totalUnitsReleased += line.Quantity.Value;
            }
        }

        if (expiredCount == 0)
        {
            activity?.SetTag("orbit.inventory.expired_count", 0);
            return Result.Success(new ExpireReservationsResult(0, 0));
        }

        // Order deterministically by SkuId ASC (big-endian) then StockItemId ASC so atomic stock updates
        // match ReserveStock/CommitReservation/ReleaseReservation lock order across concurrent transactions.
        List<AtomicStockItemLine> linesToRelease = new(aggregatedTotals.Count);
        foreach (var ((stockItemId, skuId, ruleId, bucketId, buyerId), totalQty) in aggregatedTotals
            .OrderBy(static kv => kv.Key.SkuId)
            .ThenBy(static kv => kv.Key.StockItemId.Value)
            .ThenBy(static kv => kv.Key.BucketId?.Value ?? Guid.Empty))
        {
            if (totalQty > int.MaxValue)
            {
                return Result.Failure<ExpireReservationsResult>(StockErrors.InvalidQuantity);
            }

            Result<Quantity> qtyResult = Quantity.CreatePositive((int)totalQty);
            if (qtyResult.IsFailure)
            {
                return Result.Failure<ExpireReservationsResult>(qtyResult.Error);
            }

            linesToRelease.Add(new AtomicStockItemLine(stockItemId, skuId, qtyResult.Value, ruleId, bucketId, buyerId));
        }

        if (linesToRelease.Count > 0)
        {
            Result releaseResult = await atomicStockUpdater
                .TryReleaseAsync(linesToRelease, cancellationToken)
                .ConfigureAwait(false);

            if (releaseResult.IsFailure)
            {
                return Result.Failure<ExpireReservationsResult>(releaseResult.Error);
            }
        }

        int boundedUnits = (int)Math.Min(int.MaxValue, totalUnitsReleased);
        activity?.SetTag("orbit.inventory.expired_count", expiredCount);
        activity?.SetTag("orbit.inventory.units_released", boundedUnits);
        InventoryTelemetry.ReservationsExpired.Add(expiredCount);
        InventoryTelemetry.ReservationsExpiredBatch(logger, expiredCount, boundedUnits);

        return Result.Success(new ExpireReservationsResult(expiredCount, boundedUnits));
    }
}
