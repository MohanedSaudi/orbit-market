using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Domain.Placements;
using Orbit.Modules.Ads.Domain.Wallet;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Ads.Application.Placements.BookPlacement;

internal sealed class BookPlacementCommandHandler(
    IVendorsApi vendorsApi,
    IPlacementBookingRepository bookingRepository,
    IAdWalletRepository walletRepository,
    IAdsUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<BookPlacementCommandHandler> logger)
    : ICommandHandler<BookPlacementCommand, BookPlacementResult>
{
    public async Task<Result<BookPlacementResult>> HandleAsync(
        BookPlacementCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = AdsTelemetry.ActivitySource.StartActivity("ads.placements.book");
        activity?.SetTag("orbit.ads.slot_id", request.SlotId);
        activity?.SetTag("orbit.ads.store_id", request.StoreId);

        bool isActive = await vendorsApi.IsStoreActiveAsync(request.StoreId, cancellationToken).ConfigureAwait(false);
        if (!isActive)
        {
            return BookingErrors.StoreNotActive;
        }

        Result<DateRange> periodResult = DateRange.Create(request.StartsAt, request.EndsAt);
        if (periodResult.IsFailure)
        {
            return periodResult.Error;
        }

        PlacementSlotId slotId = PlacementSlotId.From(request.SlotId);
        PlacementSlot? slot = await bookingRepository
            .GetSlotByIdForUpdateAsync(slotId, cancellationToken)
            .ConfigureAwait(false);
        if (slot is null)
        {
            return BookingErrors.SlotNotFound;
        }

        IReadOnlyList<PlacementBooking> activeBookings = await bookingRepository
            .GetActiveBookingsForSlotAsync(slotId, cancellationToken)
            .ConfigureAwait(false);
        SlotCalendar calendar = new(slotId, activeBookings);

        Result<PlacementBooking> bookingResult = PlacementBooking.Book(
            slot,
            request.StoreId,
            periodResult.Value,
            request.CreativeUrl,
            calendar,
            timeProvider);
        if (bookingResult.IsFailure)
        {
            if (bookingResult.Error == BookingErrors.SlotConflict)
            {
                AdsTelemetry.PlacementConflicts.Add(1, new KeyValuePair<string, object?>("source", "calendar"));
                AdsTelemetry.PlacementBookingConflicted(
                    logger,
                    request.SlotId,
                    request.StoreId,
                    request.StartsAt,
                    request.EndsAt,
                    "calendar");
            }

            return bookingResult.Error;
        }

        AdWallet? wallet = await walletRepository
            .GetByStoreIdAsync(request.StoreId, cancellationToken)
            .ConfigureAwait(false);
        if (wallet is null)
        {
            return WalletErrors.NotFound;
        }

        PlacementBooking booking = bookingResult.Value;
        Result<WalletEntry> debitResult = wallet.Debit(
            booking.TotalFee,
            $"placement:{booking.Id.Value:N}",
            WalletEntryKind.PlacementBookingFee,
            timeProvider);
        if (debitResult.IsFailure)
        {
            return debitResult.Error;
        }

        await bookingRepository.AddBookingAsync(booking, cancellationToken).ConfigureAwait(false);

        Result flush = await unitOfWork.FlushChangesAsync(cancellationToken).ConfigureAwait(false);
        if (flush.IsFailure)
        {
            if (flush.Error == BookingErrors.SlotConflict)
            {
                AdsTelemetry.PlacementConflicts.Add(1, new KeyValuePair<string, object?>("source", "db_exclusion"));
                AdsTelemetry.PlacementBookingConflicted(
                    logger,
                    request.SlotId,
                    request.StoreId,
                    request.StartsAt,
                    request.EndsAt,
                    "db_exclusion");
            }

            return flush.Error;
        }

        AdsTelemetry.PlacementsBooked.Add(1, new KeyValuePair<string, object?>("slot_code", slot.Code));
        AdsTelemetry.PlacementBooked(
            logger,
            booking.Id.Value,
            slot.Id.Value,
            request.StoreId,
            booking.Period.Start,
            booking.Period.End,
            booking.TotalFee.MinorUnits,
            booking.TotalFee.Currency.Code);

        return Result.Success(new BookPlacementResult(
            booking.Id.Value,
            booking.SlotId.Value,
            booking.StoreId,
            booking.Period.Start,
            booking.Period.End,
            booking.TotalFee.MinorUnits,
            booking.TotalFee.Currency.Code,
            wallet.Balance.MinorUnits));
    }
}
