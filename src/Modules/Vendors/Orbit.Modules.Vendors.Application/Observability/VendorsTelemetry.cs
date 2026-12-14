using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

namespace Orbit.Modules.Vendors.Application.Observability;

internal static class VendorsTelemetry
{
    public const string ActivitySourceName = "Orbit.Vendors";
    public const string MeterName = "Orbit.Vendors";

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);
    public static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> ApplicationActions =
        Meter.CreateCounter<long>("orbit.vendors.applications", "{action}", "Vendor application lifecycle actions by outcome.");

    public static readonly Counter<long> StoreActiveCacheLookups =
        Meter.CreateCounter<long>("orbit.vendors.store_active_cache_lookups", "{lookup}", "IVendorsApi.IsStoreActive cache hits and misses.");

    public static readonly Counter<long> MetricEventsRecorded =
        Meter.CreateCounter<long>("orbit.vendors.metric_events", "{event}", "Vendor rolling metric events ingested by kind and outcome.");

    public static readonly Counter<long> TierEvaluations =
        Meter.CreateCounter<long>("orbit.vendors.tier_evaluations", "{evaluation}", "Monthly vendor tier evaluations by transition outcome.");

    public static readonly Counter<long> PlanSubscriptions =
        Meter.CreateCounter<long>("orbit.vendors.plan_subscriptions", "{subscription}", "Vendor subscription plan transitions.");
}

internal static partial class VendorsLog
{
    [LoggerMessage(
        EventId = 4201,
        Level = LogLevel.Information,
        Message = "Vendor application '{ApplicationId}' submitted by user '{ApplicantUserId}'.")]
    public static partial void ApplicationSubmitted(ILogger logger, Guid applicationId, Guid applicantUserId);

    [LoggerMessage(
        EventId = 4202,
        Level = LogLevel.Information,
        Message = "Vendor application '{ApplicationId}' approved by reviewer '{ReviewerUserId}'; created store '{StoreId}'.")]
    public static partial void ApplicationApproved(ILogger logger, Guid applicationId, Guid reviewerUserId, Guid storeId);

    [LoggerMessage(
        EventId = 4203,
        Level = LogLevel.Information,
        Message = "Vendor application '{ApplicationId}' rejected by reviewer '{ReviewerUserId}'.")]
    public static partial void ApplicationRejected(ILogger logger, Guid applicationId, Guid reviewerUserId);

    [LoggerMessage(
        EventId = 4204,
        Level = LogLevel.Debug,
        Message = "Store active lookup for '{StoreId}' served from cache (isActive={IsActive}).")]
    public static partial void StoreActiveCacheHit(ILogger logger, Guid storeId, bool isActive);

    [LoggerMessage(
        EventId = 4205,
        Level = LogLevel.Debug,
        Message = "Store active lookup for '{StoreId}' missed cache; queried store status (isActive={IsActive}).")]
    public static partial void StoreActiveCacheMiss(ILogger logger, Guid storeId, bool isActive);

    [LoggerMessage(
        EventId = 4206,
        Level = LogLevel.Debug,
        Message = "Vendor metric event '{EventId}' ({Kind}) for store '{StoreId}' processed (inserted={Inserted}).")]
    public static partial void MetricEventProcessed(ILogger logger, Guid eventId, string kind, Guid storeId, bool inserted);

    [LoggerMessage(
        EventId = 4207,
        Level = LogLevel.Information,
        Message = "Vendor tier recalculation batch finished: evaluated={Evaluated}, upgraded={Upgraded}, downgraded={Downgraded}, warned={Warned}, skipped={Skipped}.")]
    public static partial void TierRecalculationBatchCompleted(ILogger logger, int evaluated, int upgraded, int downgraded, int warned, int skipped);

    [LoggerMessage(
        EventId = 4208,
        Level = LogLevel.Information,
        Message = "Store '{StoreId}' subscribed to Pro plan by actor '{ActorUserId}' (reduction={CommissionReductionRate}).")]
    public static partial void ProPlanSubscribed(ILogger logger, Guid storeId, Guid actorUserId, decimal commissionReductionRate);
}
