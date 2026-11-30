using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

namespace Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;

/// <summary>
/// OpenTelemetry activity source and meter constants for Orbit messaging instrumentation.
/// SDK registration and exporters are configured centrally in ORB-020.
/// </summary>
public static class MessagingTelemetry
{
    public const string ActivitySourceName = "Orbit.Messaging";

    public const string MeterName = "Orbit.Messaging";

    public const string MessagesPublishedCounterName = "orbit.messaging.published";

    public const string MessagesPublishFailedCounterName = "orbit.messaging.publish.failed";

    public const string PublishDurationHistogramName = "orbit.messaging.publish.duration";

    public const string OutboxBatchesProcessedCounterName = "orbit.outbox.batches.processed";

    public const string OutboxRowFailuresCounterName = "orbit.outbox.rows.failed";

    public const string OutboxRowsQuarantinedCounterName = "orbit.outbox.rows.quarantined";

    public const string OutboxSchemaBackoffsCounterName = "orbit.outbox.schema.backoffs";

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);

    private static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> MessagesPublished = Meter.CreateCounter<long>(
        MessagesPublishedCounterName,
        unit: "{message}",
        description: "Number of integration events confirmed by RabbitMQ.");

    public static readonly Counter<long> MessagesPublishFailed = Meter.CreateCounter<long>(
        MessagesPublishFailedCounterName,
        unit: "{message}",
        description: "Number of integration event publish attempts that failed.");

    public static readonly Histogram<double> PublishDurationMs = Meter.CreateHistogram<double>(
        PublishDurationHistogramName,
        unit: "ms",
        description: "Duration of RabbitMQ publish + broker confirmation in milliseconds.");

    public static readonly Counter<long> OutboxBatchesProcessed = Meter.CreateCounter<long>(
        OutboxBatchesProcessedCounterName,
        unit: "{batch}",
        description: "Number of non-empty outbox batches polled by the worker.");

    public static readonly Counter<long> OutboxRowFailures = Meter.CreateCounter<long>(
        OutboxRowFailuresCounterName,
        unit: "{message}",
        description: "Number of individual outbox rows that failed to publish.");

    public static readonly Counter<long> OutboxRowsQuarantined = Meter.CreateCounter<long>(
        OutboxRowsQuarantinedCounterName,
        unit: "{message}",
        description: "Number of outbox rows quarantined after exhausting maximum retry attempts.");

    public static readonly Counter<long> OutboxSchemaBackoffs = Meter.CreateCounter<long>(
        OutboxSchemaBackoffsCounterName,
        unit: "{backoff}",
        description: "Number of schema-level backoff intervals triggered due to broker or transient failures.");
}

internal static partial class MessagingLog
{
    [LoggerMessage(
        EventId = 3001,
        Level = LogLevel.Information,
        Message = "Established RabbitMQ connection '{ClientName}'.")]
    public static partial void ConnectionEstablished(ILogger logger, string clientName);

    [LoggerMessage(
        EventId = 3002,
        Level = LogLevel.Information,
        Message = "Initialized RabbitMQ topology for {ModuleCount} module exchange(s) and {QueueCount} consumer queue(s).")]
    public static partial void TopologyInitialized(ILogger logger, int moduleCount, int queueCount);

    [LoggerMessage(
        EventId = 3003,
        Level = LogLevel.Debug,
        Message = "Confirmed RabbitMQ publish for event '{EventId}' (type '{EventType}', module '{Module}', exchange '{Exchange}').")]
    public static partial void MessageConfirmed(ILogger logger, Guid eventId, string eventType, string module, string exchange);

    [LoggerMessage(
        EventId = 3004,
        Level = LogLevel.Warning,
        Message = "RabbitMQ publish failed for event '{EventId}' (type '{EventType}', module '{Module}', failure '{FailureKind}').")]
    public static partial void MessagePublishFailed(
        ILogger logger,
        Exception exception,
        Guid eventId,
        string eventType,
        string module,
        string failureKind);
}
