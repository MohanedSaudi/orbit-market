using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

namespace Orbit.Modules.Reporting;

internal static partial class ReportingTelemetry
{
    public const string SourceName = "Orbit.Modules.Reporting";

    private static readonly Meter MeterInstance = new(SourceName);

    public static readonly ActivitySource ActivitySource = new(SourceName);

    public static readonly Counter<long> ProjectionsApplied = MeterInstance.CreateCounter<long>(
        "orbit.reporting.projections.applied",
        unit: "{projection}",
        description: "Count of reporting projection upserts applied from integration events.");

    public static readonly Histogram<double> ProjectionLagMs = MeterInstance.CreateHistogram<double>(
        "orbit.reporting.projection.lag_ms",
        unit: "ms",
        description: "Lag between event occurrence time and reporting projection timestamp.");

    public static readonly Counter<long> QueriesExecuted = MeterInstance.CreateCounter<long>(
        "orbit.reporting.queries.executed",
        unit: "{query}",
        description: "Count of reporting dashboard and finance queries executed.");

    public static readonly Counter<long> ProjectionsRebuilt = MeterInstance.CreateCounter<long>(
        "orbit.reporting.projections.rebuilt",
        unit: "{rebuild}",
        description: "Count of reporting projection rebuild operations.");

    public static void RecordApplied(string projectionName, string eventType, DateTimeOffset occurredAt, DateTimeOffset projectedAt)
    {
        TagList tags = new()
        {
            { "orbit.reporting.projection", projectionName },
            { "orbit.messaging.event_type", eventType },
        };

        ProjectionsApplied.Add(1, tags);
        double lagMs = Math.Max(0, (projectedAt - occurredAt).TotalMilliseconds);
        ProjectionLagMs.Record(lagMs, tags);
    }

    public static void RecordQuery(string slice, bool isFresh)
    {
        TagList tags = new()
        {
            { "orbit.reporting.slice", slice },
            { "orbit.reporting.is_fresh", isFresh },
        };

        QueriesExecuted.Add(1, tags);
    }

    public static void RecordRebuilt(string projectionName, int eventsReplayed)
    {
        TagList tags = new()
        {
            { "orbit.reporting.projection", projectionName },
            { "orbit.reporting.events_replayed", eventsReplayed },
        };

        ProjectionsRebuilt.Add(1, tags);
    }

    [LoggerMessage(
        EventId = 6401,
        Level = LogLevel.Information,
        Message = "Vendor dashboard served for store {StoreId} ({CurrencyCode}, asOf={AsOfUtc}, fresh={IsFresh}).")]
    public static partial void VendorDashboardServed(
        ILogger logger,
        Guid storeId,
        string currencyCode,
        DateTimeOffset asOfUtc,
        bool isFresh);

    [LoggerMessage(
        EventId = 6402,
        Level = LogLevel.Information,
        Message = "Admin dashboard served ({FromDate}..{ToDate}, currency={CurrencyCode}, asOf={AsOfUtc}, fresh={IsFresh}).")]
    public static partial void AdminDashboardServed(
        ILogger logger,
        DateOnly fromDate,
        DateOnly toDate,
        string currencyCode,
        DateTimeOffset asOfUtc,
        bool isFresh);

    [LoggerMessage(
        EventId = 6403,
        Level = LogLevel.Information,
        Message = "Finance trial balance delegated to IPaymentsApi (currency={CurrencyCode}, asOf={AsOfUtc}, lines={LineCount}).")]
    public static partial void FinanceTrialBalanceServed(
        ILogger logger,
        string currencyCode,
        DateTimeOffset asOfUtc,
        int lineCount);

    [LoggerMessage(
        EventId = 6404,
        Level = LogLevel.Warning,
        Message = "Finance trial balance imbalanced from IPaymentsApi (currency={CurrencyCode}, asOf={AsOfUtc}, debits={Debits}, credits={Credits}).")]
    public static partial void FinanceTrialBalanceImbalanced(
        ILogger logger,
        string currencyCode,
        DateTimeOffset asOfUtc,
        long debits,
        long credits);

    [LoggerMessage(
        EventId = 6405,
        Level = LogLevel.Information,
        Message = "Rebuilt reporting projection {ProjectionName}: replayed {EventsReplayed} inbox events at {RebuiltAtUtc}.")]
    public static partial void ProjectionRebuilt(
        ILogger logger,
        string projectionName,
        int eventsReplayed,
        DateTimeOffset rebuiltAtUtc);

    [LoggerMessage(
        EventId = 6406,
        Level = LogLevel.Information,
        Message = "Scheduled reporting export {ExportId} (job={JobId}, dataset={Dataset}, format={Format}).")]
    public static partial void ExportScheduled(
        ILogger logger,
        Guid exportId,
        string jobId,
        Exports.ReportExportDataset dataset,
        Exports.ReportExportFormat format);

    [LoggerMessage(
        EventId = 6407,
        Level = LogLevel.Information,
        Message = "Generated reporting export {ExportId} ({Dataset}, {Format}, {ByteCount} bytes).")]
    public static partial void ExportGenerated(
        ILogger logger,
        Guid exportId,
        Exports.ReportExportDataset dataset,
        Exports.ReportExportFormat format,
        int byteCount);
}
