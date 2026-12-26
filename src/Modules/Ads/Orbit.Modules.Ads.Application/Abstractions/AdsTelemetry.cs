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

    public static readonly Counter<long> ClicksCharged = Meter.CreateCounter<long>(
        "orbit.ads.clicks.charged",
        unit: "{click}",
        description: "Valid sponsored ad clicks atomically billed.");

    public static readonly Counter<long> ClicksDiscarded = Meter.CreateCounter<long>(
        "orbit.ads.clicks.discarded",
        unit: "{click}",
        description: "Invalid sponsored ad clicks discarded without billing.");

    public static readonly Counter<long> DailyBudgetsReset = Meter.CreateCounter<long>(
        "orbit.ads.budgets.reset",
        unit: "{campaign}",
        description: "Campaign daily budgets reset by background job.");

    public static readonly Counter<long> SpendSettlementBatches = Meter.CreateCounter<long>(
        "orbit.ads.spend.settled_batches",
        unit: "{batch}",
        description: "Hourly campaign ad spend rollup batches settled to Payments outbox.");

    public static readonly Counter<long> CampaignsAutoPaused = Meter.CreateCounter<long>(
        "orbit.ads.campaigns.auto_paused",
        unit: "{campaign}",
        description: "Campaigns auto-paused by eligibility integration events.");

    public static readonly Counter<long> SponsoredSlotsServed = Meter.CreateCounter<long>(
        "orbit.ads.auction.slots_served",
        unit: "{slot}",
        description: "Sponsored auction slots returned to callers.");

    public static readonly Counter<long> CampaignsCreated = Meter.CreateCounter<long>(
        "orbit.ads.campaigns.created",
        unit: "{campaign}",
        description: "Advertising campaigns created by vendors.");

    public static readonly Counter<long> CampaignsControlsUpdated = Meter.CreateCounter<long>(
        "orbit.ads.campaigns.controls_updated",
        unit: "{campaign}",
        description: "Advertising campaign bid/budget control updates.");

    public static readonly Counter<long> CampaignsStatusChanged = Meter.CreateCounter<long>(
        "orbit.ads.campaigns.status_changed",
        unit: "{campaign}",
        description: "Advertising campaign status transitions.");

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

    [LoggerMessage(
        EventId = 10908,
        Level = LogLevel.Information,
        Message = "Charged ad click {ClickId} for campaign {CampaignId}, store {StoreId} ({AmountMinorUnits} {CurrencyCode}), walletAfter={WalletBalanceAfterMinorUnits}")]
    public static partial void ClickCharged(
        ILogger logger,
        Guid clickId,
        Guid campaignId,
        Guid storeId,
        long amountMinorUnits,
        string currencyCode,
        long walletBalanceAfterMinorUnits);

    [LoggerMessage(
        EventId = 10909,
        Level = LogLevel.Warning,
        Message = "Discarded invalid ad click {ClickId} for campaign {CampaignId}, store {StoreId}: validity={Validity}, reason={Reason}")]
    public static partial void ClickDiscarded(
        ILogger logger,
        Guid clickId,
        Guid campaignId,
        Guid storeId,
        string validity,
        string reason);

    [LoggerMessage(
        EventId = 10910,
        Level = LogLevel.Information,
        Message = "DailyBudgetResetJob completed for {TargetDate}: totalReset={TotalReset}, reactivated={Reactivated}, batches={BatchesExecuted}")]
    public static partial void DailyBudgetResetJobCompleted(
        ILogger logger,
        DateOnly targetDate,
        int totalReset,
        int reactivated,
        int batchesExecuted);

    [LoggerMessage(
        EventId = 10911,
        Level = LogLevel.Information,
        Message = "AdSpendSettlementJob completed: batchesSettled={BatchesSettled}, clicksSettled={ClicksSettled}, totalMinorUnits={TotalAmountMinorUnits}")]
    public static partial void AdSpendSettlementJobCompleted(
        ILogger logger,
        int batchesSettled,
        int clicksSettled,
        long totalAmountMinorUnits);

    [LoggerMessage(
        EventId = 10912,
        Level = LogLevel.Warning,
        Message = "Skipping stock-out campaign pause for event {EventId}: variant {SkuId} in store {StoreId} was not found in Catalog.")]
    public static partial void StockOutVariantNotFound(
        ILogger logger,
        Guid eventId,
        Guid skuId,
        Guid storeId);

    [LoggerMessage(
        EventId = 10913,
        Level = LogLevel.Information,
        Message = "Auto-paused {PausedCount} campaigns for store {StoreId}, product {ProductId} on stock-out event {EventId}.")]
    public static partial void CampaignsPausedOnStockOut(
        ILogger logger,
        int pausedCount,
        Guid storeId,
        Guid productId,
        Guid eventId);

    [LoggerMessage(
        EventId = 10914,
        Level = LogLevel.Information,
        Message = "Auto-paused {PausedCount} campaigns for store {StoreId}, product {ProductId} on unpublish event {EventId}.")]
    public static partial void CampaignsPausedOnProductUnpublished(
        ILogger logger,
        int pausedCount,
        Guid storeId,
        Guid productId,
        Guid eventId);

    [LoggerMessage(
        EventId = 10915,
        Level = LogLevel.Information,
        Message = "Auto-paused {PausedCount} campaigns for suspended store {StoreId} on event {EventId}.")]
    public static partial void CampaignsPausedOnVendorSuspended(
        ILogger logger,
        int pausedCount,
        Guid storeId,
        Guid eventId);

    [LoggerMessage(
        EventId = 10917,
        Level = LogLevel.Information,
        Message = "Created campaign {CampaignId} for store {StoreId} (maxCpc={MaxCpcMinorUnits}, dailyBudget={DailyBudgetLimitMinorUnits} {CurrencyCode}).")]
    public static partial void CampaignCreated(
        ILogger logger,
        Guid campaignId,
        Guid storeId,
        long maxCpcMinorUnits,
        long dailyBudgetLimitMinorUnits,
        string currencyCode);

    [LoggerMessage(
        EventId = 10918,
        Level = LogLevel.Information,
        Message = "Updated controls for campaign {CampaignId} in store {StoreId} (maxCpc={MaxCpcMinorUnits}, dailyBudget={DailyBudgetLimitMinorUnits}).")]
    public static partial void CampaignControlsUpdated(
        ILogger logger,
        Guid campaignId,
        Guid storeId,
        long maxCpcMinorUnits,
        long dailyBudgetLimitMinorUnits);

    [LoggerMessage(
        EventId = 10919,
        Level = LogLevel.Information,
        Message = "Transitioned campaign {CampaignId} in store {StoreId} to status {Status}.")]
    public static partial void CampaignStatusChanged(
        ILogger logger,
        Guid campaignId,
        Guid storeId,
        string status);
}
