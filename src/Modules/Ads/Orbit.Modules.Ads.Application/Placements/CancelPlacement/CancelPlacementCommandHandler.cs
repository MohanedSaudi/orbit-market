using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Domain.Placements;
using Orbit.Modules.Ads.Domain.Wallet;

namespace Orbit.Modules.Ads.Application.Placements.CancelPlacement;

internal sealed class CancelPlacementCommandHandler(
    IPlacementBookingRepository bookingRepository,
    IAdWalletRepository walletRepository,
    IAdsUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<CancelPlacementCommandHandler> logger)
    : ICommandHandler<CancelPlacementCommand, CancelPlacementResult>
{
    public async Task<Result<CancelPlacementResult>> HandleAsync(
        CancelPlacementCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = AdsTelemetry.ActivitySource.StartActivity("ads.placements.cancel");
        activity?.SetTag("orbit.ads.booking_id", request.BookingId);
        activity?.SetTag("orbit.ads.by_platform", request.CancelledByPlatform);

        PlacementBooking? booking = await bookingRepository
            .GetBookingByIdAsync(PlacementBookingId.From(request.BookingId), cancellationToken)
            .ConfigureAwait(false);
        if (booking is null)
        {
            return BookingErrors.BookingNotFound;
        }

        if (!request.CancelledByPlatform && booking.StoreId != request.StoreId)
        {
            return BookingErrors.Forbidden;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Money refundAmount = request.CancelledByPlatform
            ? booking.CalculateProRataRefund(now)
            : Money.Zero(booking.TotalFee.Currency);

        Result cancelResult = booking.Cancel(timeProvider);
        if (cancelResult.IsFailure)
        {
            return cancelResult.Error;
        }

        if (refundAmount.MinorUnits > 0)
        {
            AdWallet? wallet = await walletRepository
                .GetByStoreIdAsync(booking.StoreId, cancellationToken)
                .ConfigureAwait(false);
            if (wallet is null)
            {
                return WalletErrors.NotFound;
            }

            Result<WalletEntry> refundResult = wallet.Refund(
                refundAmount,
                $"placement-refund:{booking.Id.Value:N}",
                WalletEntryKind.PlacementRefund,
                timeProvider);
            if (refundResult.IsFailure)
            {
                return refundResult.Error;
            }
        }

        Result flush = await unitOfWork.FlushChangesAsync(cancellationToken).ConfigureAwait(false);
        if (flush.IsFailure)
        {
            return flush.Error;
        }

        AdsTelemetry.PlacementsCancelled.Add(
            1,
            new KeyValuePair<string, object?>("by_platform", request.CancelledByPlatform));
        AdsTelemetry.PlacementCancelled(
            logger,
            booking.Id.Value,
            booking.StoreId,
            request.CancelledByPlatform,
            refundAmount.MinorUnits,
            refundAmount.Currency.Code);

        return Result.Success(new CancelPlacementResult(
            booking.Id.Value,
            refundAmount.MinorUnits,
            refundAmount.Currency.Code));
    }
}
