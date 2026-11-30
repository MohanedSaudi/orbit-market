using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Orbit.BuildingBlocks.Infrastructure.Observability;

/// <summary>
/// Shared OpenTelemetry <see cref="ActivitySource"/> and <see cref="Meter"/> definitions for Orbit HTTP RED metrics
/// and outbox lag gauges, plus canonical <c>Orbit.*</c> telemetry names registered across all hosts.
/// </summary>
public static class OrbitObservabilityTelemetry
{
    public const string ActivitySourceName = "Orbit.Observability";
    public const string MeterName = "Orbit.Observability";

    public const string HttpRequestsCounterName = "orbit.http.requests";
    public const string HttpErrorsCounterName = "orbit.http.errors";
    public const string HttpRequestDurationHistogramName = "orbit.http.request.duration";
    public const string OutboxLagSecondsGaugeName = "orbit.outbox.lag.seconds";
    public const string OutboxPendingGaugeName = "orbit.outbox.pending";

    public static readonly string[] AllActivitySourceNames =
    [
        ActivitySourceName,
        "Orbit.Dispatcher",
        "Orbit.Messaging",
        "Orbit.Persistence",
        "Orbit.Jobs",
        "Orbit.Identity",
        "Orbit.Bff",
        "Yarp.ReverseProxy",
    ];

    public static readonly string[] AllMeterNames =
    [
        MeterName,
        "Orbit.Dispatcher",
        "Orbit.Messaging",
        "Orbit.Persistence",
        "Orbit.Jobs",
        "Orbit.Identity",
        "Orbit.Bff",
    ];

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);
    public static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> HttpRequests = Meter.CreateCounter<long>(
        HttpRequestsCounterName,
        unit: "{request}",
        description: "Total HTTP requests processed by Orbit hosts.");

    public static readonly Counter<long> HttpErrors = Meter.CreateCounter<long>(
        HttpErrorsCounterName,
        unit: "{error}",
        description: "HTTP requests resulting in 5xx responses or unhandled faults.");

    public static readonly Histogram<double> HttpRequestDurationMs = Meter.CreateHistogram<double>(
        HttpRequestDurationHistogramName,
        unit: "ms",
        description: "HTTP request duration in milliseconds.");

    private static readonly ConcurrentDictionary<string, OutboxLagSnapshot> OutboxLags = new(StringComparer.Ordinal);

    public static readonly ObservableGauge<double> OutboxLagSeconds = Meter.CreateObservableGauge(
        OutboxLagSecondsGaugeName,
        observeValues: ObserveOutboxLagSeconds,
        unit: "s",
        description: "Age in seconds of the oldest unprocessed outbox message per module schema.");

    public static readonly ObservableGauge<long> OutboxPendingCount = Meter.CreateObservableGauge(
        OutboxPendingGaugeName,
        observeValues: ObserveOutboxPending,
        unit: "{message}",
        description: "Number of unprocessed outbox messages per module schema.");

    public static void RecordOutboxLag(string module, string schema, long pendingCount, double lagSeconds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(module);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        OutboxLags[schema] = new OutboxLagSnapshot(module, schema, Math.Max(0, pendingCount), Math.Max(0d, lagSeconds));
    }

    private static IEnumerable<Measurement<double>> ObserveOutboxLagSeconds()
    {
        foreach (OutboxLagSnapshot snapshot in OutboxLags.Values)
        {
            yield return new Measurement<double>(
                snapshot.LagSeconds,
                new KeyValuePair<string, object?>("orbit.messaging.module", snapshot.Module),
                new KeyValuePair<string, object?>("orbit.db.schema", snapshot.Schema));
        }
    }

    private static IEnumerable<Measurement<long>> ObserveOutboxPending()
    {
        foreach (OutboxLagSnapshot snapshot in OutboxLags.Values)
        {
            yield return new Measurement<long>(
                snapshot.PendingCount,
                new KeyValuePair<string, object?>("orbit.messaging.module", snapshot.Module),
                new KeyValuePair<string, object?>("orbit.db.schema", snapshot.Schema));
        }
    }

    private sealed record OutboxLagSnapshot(string Module, string Schema, long PendingCount, double LagSeconds);
}
