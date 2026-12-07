using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Orbit.Api.Admin;

internal static partial class DlqReplayTelemetry
{
    public const string SourceName = "Orbit.Api.Admin";

    public static readonly ActivitySource ActivitySource = new(SourceName);

    private static readonly Meter Meter = new(SourceName);

    public static readonly Counter<long> DlqMessagesReplayed = Meter.CreateCounter<long>(
        "orbit.admin.dlq.replayed",
        unit: "{message}",
        description: "Number of dead-letter queue messages replayed by administrators.");

    [LoggerMessage(
        EventId = 9101,
        Level = LogLevel.Information,
        Message = "DLQ replay audit: Actor={ActorId} Queue={QueueName} DlqQueue={DlqQueueName} ReplayedCount={ReplayedCount} Reason={Reason}")]
    public static partial void DlqReplayBatchAudited(
        ILogger logger,
        string actorId,
        string queueName,
        string dlqQueueName,
        int replayedCount,
        string reason);

    [LoggerMessage(
        EventId = 9102,
        Level = LogLevel.Information,
        Message = "DLQ message replayed: Actor={ActorId} Queue={QueueName} MessageId={MessageId} EventType={EventType} CorrelationId={CorrelationId}")]
    public static partial void DlqMessageReplayedAudited(
        ILogger logger,
        string actorId,
        string queueName,
        string messageId,
        string eventType,
        string correlationId);

    [LoggerMessage(
        EventId = 9103,
        Level = LogLevel.Warning,
        Message = "DLQ replay failed: Actor={ActorId} Queue={QueueName} ErrorCode={ErrorCode} Description={Description}")]
    public static partial void DlqReplayFailed(
        ILogger logger,
        string actorId,
        string queueName,
        string errorCode,
        string description);
}
