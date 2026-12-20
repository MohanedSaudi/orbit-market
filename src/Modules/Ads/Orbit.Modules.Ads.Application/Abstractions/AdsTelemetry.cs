using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

namespace Orbit.Modules.Ads.Application.Abstractions;

internal static partial class AdsTelemetry
{
    public const string ActivitySourceName = "Orbit.Modules.Ads";
    public const string MeterName = "Orbit.Modules.Ads";

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);

    private static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> WalletTopUpsInitiated = Meter.CreateCounter<long>(
        "orbit.ads.wallet.topups.initiated",
        unit: "{request}",
        description: "Ad wallet top-up payment initiations.");

    public static readonly Counter<long> WalletTopUpsCredited = Meter.CreateCounter<long>(
        "orbit.ads.wallet.topups.credited",
        unit: "{credit}",
        description: "Ad wallet top-ups credited from payment confirmation.");

    public static readonly Counter<long> WalletSalesTransfers = Meter.CreateCounter<long>(
        "orbit.ads.wallet.sales_transfers",
        unit: "{transfer}",
        description: "Transfers from vendor sales balance into ad wallets.");

    public static readonly Counter<long> PlacementsBooked = Meter.CreateCounter<long>(
        "orbit.ads.placements.booked",
        unit: "{booking}",
        description: "Fixed placement slots booked.");

    public static readonly Counter<long> PlacementConflicts = Meter.CreateCounter<long>(
        "orbit.ads.placements.conflicts",
        unit: "{conflict}",
        description: "Fixed placement booking conflicts (409).");

    public static readonly Counter<long> PlacementsCancelled = Meter.CreateCounter<long>(
        "orbit.ads.placements.cancelled",
        unit: "{booking}",
        description: "Fixed placement bookings cancelled.");

    public static readonly Counter<long> PlacementsExpired = Meter.CreateCounter<long>(
        "orbit.ads.placements.expired",
        unit: "{booking}",
        description: "Fixed placement bookings expired by background job.");

    [LoggerMessage(
        EventId = 10901,
        Level = LogLevel.Information,
        Message = "Initiated ad wallet top-up {TopUpId} for store {StoreId} ({AmountMinorUnits} {CurrencyCode}), paymentIntent={PaymentIntentId}")]
    public static partial void WalletTopUpInitiated(
        ILogger logger,
        Guid topUpId,
        Guid storeId,
        long amountMinorUnits,
        string currencyCode,
        Guid paymentIntentId);

    [LoggerMessage(
        EventId = 10902,
        Level = LogLevel.Information,
        Message = "Credited ad wallet {WalletId} for store {StoreId} from top-up event {EventId} ({AmountMinorUnits} {CurrencyCode})")]
    public static partial void WalletTopUpCredited(
        ILogger logger,
        Guid walletId,
        Guid storeId,
        Guid eventId,
        long amountMinorUnits,
        string currencyCode);

    [LoggerMessage(
        EventId = 10903,
        Level = LogLevel.Information,
        Message = "Transferred {AmountMinorUnits} {CurrencyCode} from sales balance to ad wallet {WalletId} for store {StoreId}")]
    public static partial void WalletSalesTransferCompleted(
        ILogger logger,
        Guid walletId,
        Guid storeId,
        long amountMinorUnits,
        string currencyCode);

    [LoggerMessage(
        EventId = 10904,
        Level = LogLevel.Information,
        Message = "Booked placement {BookingId} on slot {SlotId} for store {StoreId} ({StartsAt}..{EndsAt}, fee={FeeMinorUnits} {CurrencyCode})")]
    public static partial void PlacementBooked(
        ILogger logger,
        Guid bookingId,
        Guid slotId,
        Guid storeId,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        long feeMinorUnits,
        string currencyCode);

    [LoggerMessage(
        EventId = 10905,
        Level = LogLevel.Warning,
        Message = "Placement booking conflict on slot {SlotId} for store {StoreId} ({StartsAt}..{EndsAt}), source={Source}")]
    public static partial void PlacementBookingConflicted(
        ILogger logger,
        Guid slotId,
        Guid storeId,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        string source);

    [LoggerMessage(
        EventId = 10906,
        Level = LogLevel.Information,
        Message = "Cancelled placement {BookingId} for store {StoreId} (byPlatform={CancelledByPlatform}, refund={RefundMinorUnits} {CurrencyCode})")]
    public static partial void PlacementCancelled(
        ILogger logger,
        Guid bookingId,
        Guid storeId,
        bool cancelledByPlatform,
        long refundMinorUnits,
        string currencyCode);

    [LoggerMessage(
        EventId = 10907,
        Level = LogLevel.Information,
        Message = "ExpirePlacementsJob completed: totalExpired={TotalExpired}, batchesExecuted={BatchesExecuted}")]
    public static partial void ExpirePlacementsJobCompleted(
        ILogger logger,
        int totalExpired,
        int batchesExecuted);
}
