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
}
