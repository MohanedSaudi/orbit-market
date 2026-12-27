using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

namespace Orbit.Modules.Pricing.Application.Abstractions;

internal static partial class PricingTelemetry
{
    public const string ActivitySourceName = "Orbit.Modules.Pricing";
    public const string MeterName = "Orbit.Modules.Pricing";

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);
    private static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> PricesUpdated =
        Meter.CreateCounter<long>("pricing.prices.updated", description: "SKU prices updated by vendors or admins.");

    public static readonly Counter<long> CartsPriced =
        Meter.CreateCounter<long>("pricing.carts.priced", description: "Cart pricing attempts by outcome.");

    public static readonly Counter<long> CatalogEventsProcessed =
        Meter.CreateCounter<long>("pricing.catalog_events.processed", description: "Catalog events processed by Pricing.");

    public static readonly Counter<long> CouponRedemptions =
        Meter.CreateCounter<long>("pricing.coupons.redemptions", description: "Coupon redemption attempts by outcome.");

    public static readonly Counter<long> CouponReverts =
        Meter.CreateCounter<long>("pricing.coupons.reverts", description: "Coupon redemption reverts processed.");

    public static readonly Counter<long> CouponsExhausted =
        Meter.CreateCounter<long>("pricing.coupons.exhausted", description: "Coupons that reached their global cap.");

    public static readonly Counter<long> PromotionBudgetReservations =
        Meter.CreateCounter<long>("pricing.promotions.budget_reservations", description: "Vendor promotion budget reservation attempts by outcome.");

    public static readonly Counter<long> PromotionBudgetReverts =
        Meter.CreateCounter<long>("pricing.promotions.budget_reverts", description: "Vendor promotion budget reverts processed.");

    public static readonly Counter<long> PromotionBudgetsExhausted =
        Meter.CreateCounter<long>("pricing.promotions.budgets_exhausted", description: "Vendor promotions that reached their total budget cap.");

    public static readonly Counter<long> PromotionsCreated =
        Meter.CreateCounter<long>("pricing.promotions.created", description: "Vendor promotions and campaign opt-ins created.");

    public static readonly Counter<long> PromotionsExpired =
        Meter.CreateCounter<long>("pricing.promotions.expired", description: "Promotions automatically expired after their end date.");

    [LoggerMessage(
        EventId = 6201,
        Level = LogLevel.Information,
        Message = "Processed ProductPublished event {EventId} for product {ProductId} (store {StoreId}): ensured {EntryCount} default price entry(ies).")]
    public static partial void ProductPublishedProcessed(
        ILogger logger,
        Guid eventId,
        Guid productId,
        Guid storeId,
        int entryCount);

    [LoggerMessage(
        EventId = 6202,
        Level = LogLevel.Information,
        Message = "Updated EGP price for SKU {SkuId} in store {StoreId} to {NewPriceMinorUnits} minor units.")]
    public static partial void PriceUpdated(
        ILogger logger,
        Guid skuId,
        Guid storeId,
        long newPriceMinorUnits);

    [LoggerMessage(
        EventId = 6203,
        Level = LogLevel.Information,
        Message = "Priced cart snapshot {SnapshotId} with {LineCount} line(s): net={TotalNetMinorUnits}, vat={TotalTaxMinorUnits}, shipping={TotalShippingMinorUnits}, grand={GrandTotalMinorUnits} EGP minor units.")]
    public static partial void CartPriced(
        ILogger logger,
        Guid snapshotId,
        int lineCount,
        long totalNetMinorUnits,
        long totalTaxMinorUnits,
        long totalShippingMinorUnits,
        long grandTotalMinorUnits);

    [LoggerMessage(
        EventId = 6204,
        Level = LogLevel.Warning,
        Message = "Cart pricing failed with {ErrorCode}: {ErrorDescription}.")]
    public static partial void CartPricingFailed(
        ILogger logger,
        string errorCode,
        string errorDescription);

    [LoggerMessage(
        EventId = 6205,
        Level = LogLevel.Information,
        Message = "Redeemed coupon {CouponId} ({CouponCode}) for order group {OrderGroupId} (buyer {BuyerId}): used={UsedCount}/{GlobalCap}.")]
    public static partial void CouponRedeemed(
        ILogger logger,
        Guid couponId,
        string couponCode,
        Guid orderGroupId,
        Guid buyerId,
        int usedCount,
        int? globalCap);

    [LoggerMessage(
        EventId = 6206,
        Level = LogLevel.Warning,
        Message = "Coupon {CouponId} ({CouponCode}) exhausted its global cap of {GlobalCap} (store {StoreId}).")]
    public static partial void CouponExhausted(
        ILogger logger,
        Guid couponId,
        string couponCode,
        Guid storeId,
        int globalCap);

    [LoggerMessage(
        EventId = 6207,
        Level = LogLevel.Information,
        Message = "Reverted {CouponCount} coupon redemption(s) and {PromotionCount} promotion budget usage(s) for order group {OrderGroupId} (reason: {Reason}).")]
    public static partial void CouponAndPromotionReverted(
        ILogger logger,
        Guid orderGroupId,
        int couponCount,
        int promotionCount,
        string reason);

    [LoggerMessage(
        EventId = 6208,
        Level = LogLevel.Warning,
        Message = "Atomic counter revert rejected for {TargetType} {TargetId} (details: {Details}).")]
    public static partial void AtomicCounterRevertRejected(
        ILogger logger,
        string targetType,
        Guid targetId,
        string details);

    [LoggerMessage(
        EventId = 6209,
        Level = LogLevel.Information,
        Message = "Created vendor promotion {PromotionId} for store {StoreId} (campaign={CampaignId}).")]
    public static partial void PromotionCreated(
        ILogger logger,
        Guid promotionId,
        Guid storeId,
        Guid? campaignId);

    [LoggerMessage(
        EventId = 6210,
        Level = LogLevel.Information,
        Message = "Expired {ExpiredCount} promotion(s) whose end date had passed.")]
    public static partial void PromotionsExpiredBatch(
        ILogger logger,
        int expiredCount);

    [LoggerMessage(
        EventId = 6211,
        Level = LogLevel.Information,
        Message = "Created platform campaign {CampaignId} ({Name}).")]
    public static partial void PlatformCampaignCreated(
        ILogger logger,
        Guid campaignId,
        string name);

    [LoggerMessage(
        EventId = 6212,
        Level = LogLevel.Information,
        Message = "Created coupon {CouponId} ({Code}) for store {StoreId}.")]
    public static partial void CouponCreated(
        ILogger logger,
        Guid couponId,
        string code,
        Guid storeId);

    [LoggerMessage(
        EventId = 6213,
        Level = LogLevel.Information,
        Message = "Confirmed OrderGroupPlaced {OrderGroupId}: coupon={CouponOutcome}, promotions={PromotionOutcome}.")]
    public static partial void OrderGroupPlacedConfirmed(
        ILogger logger,
        Guid orderGroupId,
        string couponOutcome,
        string promotionOutcome);

    [LoggerMessage(
        EventId = 6214,
        Level = LogLevel.Warning,
        Message = "OrderGroupPlaced {OrderGroupId} {TargetKind} confirmation rejected with {ErrorCode}: {ErrorDescription}.")]
    public static partial void OrderGroupPlacedConfirmationRejected(
        ILogger logger,
        Guid orderGroupId,
        string targetKind,
        string errorCode,
        string errorDescription);

    [LoggerMessage(
        EventId = 6215,
        Level = LogLevel.Warning,
        Message = "Promotion {PromotionId} (store {StoreId}) exhausted its total budget cap of {TotalBudgetMinorUnits} {CurrencyCode}.")]
    public static partial void PromotionBudgetExhausted(
        ILogger logger,
        Guid promotionId,
        Guid storeId,
        long totalBudgetMinorUnits,
        string currencyCode);
}
