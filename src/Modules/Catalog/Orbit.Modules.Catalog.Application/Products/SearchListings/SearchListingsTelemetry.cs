using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

using Orbit.Modules.Catalog.Application.Categories;

namespace Orbit.Modules.Catalog.Application.Products.SearchListings;

internal static partial class SearchListingsTelemetry
{
    public static readonly Histogram<double> SearchDurationMs =
        CategoryTelemetry.Meter.CreateHistogram<double>(
            "orbit.catalog.search.duration",
            "ms",
            "Duration of Catalog SearchListings read queries in milliseconds.");

    public static readonly Counter<long> SearchRequests =
        CategoryTelemetry.Meter.CreateCounter<long>(
            "orbit.catalog.search.requests",
            "{request}",
            "Total Catalog SearchListings queries executed by sort mode and outcome.");

    public static readonly Counter<long> CacheEvents =
        CategoryTelemetry.Meter.CreateCounter<long>(
            "orbit.catalog.cache.events",
            "{event}",
            "Catalog listing cache hits, misses, writes, errors, and invalidations.");

    [LoggerMessage(
        EventId = 4320,
        Level = LogLevel.Information,
        Message = "SearchListings executed with sort '{SortBy}', hasQuery={HasQuery}, hasFilters={HasFilters}, returned={ResultCount} in {DurationMs:F2}ms.")]
    public static partial void SearchExecuted(
        ILogger logger,
        string sortBy,
        bool hasQuery,
        bool hasFilters,
        int resultCount,
        double durationMs);

    [LoggerMessage(
        EventId = 4321,
        Level = LogLevel.Information,
        Message = "Purged {EvictedCount} cached catalog search entries across {TagCount} cache tags.")]
    public static partial void CacheTagsInvalidated(ILogger logger, long evictedCount, int tagCount);

    [LoggerMessage(
        EventId = 4322,
        Level = LogLevel.Warning,
        Message = "Catalog listing cache operation '{Operation}' failed for key '{Key}'. Falling back to database.")]
    public static partial void CacheOperationFailed(ILogger logger, string operation, string key, Exception exception);
}
