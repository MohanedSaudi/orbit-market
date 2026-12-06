using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Orbit.Modules.Reporting;

internal static class ReportingTelemetry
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
}
