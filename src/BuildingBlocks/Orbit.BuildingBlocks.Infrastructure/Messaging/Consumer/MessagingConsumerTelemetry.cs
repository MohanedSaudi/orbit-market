using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;

namespace Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;

/// <summary>
/// Consumer OpenTelemetry metrics on the shared <c>Orbit.Messaging</c> meter (no OTel SDK packages;
/// exporters are configured centrally in ORB-020).
/// </summary>
public static class MessagingConsumerTelemetry
{
    public const string HandlerAttemptsCounterName = "orbit.messaging.handler.attempts";

    public const string MessagesConsumedCounterName = "orbit.messaging.consumed";

    public const string MessagesDuplicatesCounterName = "orbit.messaging.duplicates";

    public const string MessagesFailedCounterName = "orbit.messaging.failed";

    public const string MessagesRetriesCounterName = "orbit.messaging.retries";

    public const string MessagesDlqCounterName = "orbit.messaging.dlq";

    public const string TransferFailuresCounterName = "orbit.messaging.transfer.failed";

    public const string CommitUnknownCounterName = "orbit.messaging.commit.unknown";

    public const string AckFailuresCounterName = "orbit.messaging.ack.failed";

    public const string IdentityCollisionsCounterName = "orbit.messaging.identity.collisions";

    public const string TransactionViolationsCounterName = "orbit.messaging.tx.violations";

    public const string InfrastructureFailuresCounterName = "orbit.messaging.infrastructure.failures";

    public const string ProcessingDurationHistogramName = "orbit.messaging.processing.duration";

    public const string TransactionDurationHistogramName = "orbit.messaging.transaction.duration";

    public const string MessagesInFlightCounterName = "orbit.messaging.inflight";

    private static readonly Meter Meter = new(MessagingTelemetry.MeterName);

    public static readonly Counter<long> HandlerAttempts = Meter.CreateCounter<long>(
        HandlerAttemptsCounterName,
        unit: "{attempt}",
        description: "Number of integration event handler pipeline attempts executed after acquiring the inbox gate.");

    public static readonly Counter<long> MessagesConsumed = Meter.CreateCounter<long>(
        MessagesConsumedCounterName,
        unit: "{message}",
        description: "Number of integration events successfully consumed (processed, duplicate, or commit_verified).");

    public static readonly Counter<long> MessagesDuplicates = Meter.CreateCounter<long>(
        MessagesDuplicatesCounterName,
        unit: "{message}",
        description: "Number of legitimate duplicate integration events skipped via transactional inbox gate.");

    public static readonly Counter<long> MessagesFailed = Meter.CreateCounter<long>(
        MessagesFailedCounterName,
        unit: "{message}",
        description: "Number of integration event deliveries that failed validation or handler execution.");

    public static readonly Counter<long> MessagesRetries = Meter.CreateCounter<long>(
        MessagesRetriesCounterName,
        unit: "{message}",
        description: "Number of integration events confirmed onto a retry TTL queue.");

    public static readonly Counter<long> MessagesDlq = Meter.CreateCounter<long>(
        MessagesDlqCounterName,
        unit: "{message}",
        description: "Number of integration events confirmed onto a dead-letter queue.");

    public static readonly Counter<long> TransferFailures = Meter.CreateCounter<long>(
        TransferFailuresCounterName,
        unit: "{failure}",
        description: "Number of retry or DLQ publication attempts that failed broker confirmation.");

    public static readonly Counter<long> CommitUnknown = Meter.CreateCounter<long>(
        CommitUnknownCounterName,
        unit: "{event}",
        description: "Number of ambiguous PostgreSQL CommitAsync failures requiring fresh-connection verification.");

    public static readonly Counter<long> AckFailures = Meter.CreateCounter<long>(
        AckFailuresCounterName,
        unit: "{failure}",
        description: "Number of RabbitMQ transport acknowledgement failures after committed DB work or confirmed transfer.");

    public static readonly Counter<long> IdentityCollisions = Meter.CreateCounter<long>(
        IdentityCollisionsCounterName,
        unit: "{collision}",
        description: "Number of incompatible EventId collisions detected against persisted inbox records.");

    public static readonly Counter<long> TransactionViolations = Meter.CreateCounter<long>(
        TransactionViolationsCounterName,
        unit: "{violation}",
        description: "Number of handler transaction ownership violations detected.");

    public static readonly Counter<long> InfrastructureFailures = Meter.CreateCounter<long>(
        InfrastructureFailuresCounterName,
        unit: "{failure}",
        description: "Number of critical runtime configuration or invariant failures causing queue suspension.");

    public static readonly Histogram<double> ProcessingDurationMs = Meter.CreateHistogram<double>(
        ProcessingDurationHistogramName,
        unit: "ms",
        description: "Total end-to-end delivery processing duration in milliseconds.");

    public static readonly Histogram<double> TransactionDurationMs = Meter.CreateHistogram<double>(
        TransactionDurationHistogramName,
        unit: "ms",
        description: "Consumer database transaction duration (inbox gate + handlers + commit) in milliseconds.");

    public static readonly UpDownCounter<long> MessagesInFlight = Meter.CreateUpDownCounter<long>(
        MessagesInFlightCounterName,
        unit: "{message}",
        description: "Number of integration event deliveries currently executing in-flight.");
}

internal static partial class ConsumerLog
{
    [LoggerMessage(
        EventId = 3201,
        Level = LogLevel.Information,
        Message = "Started RabbitMQ consumer on queue '{Queue}' (module '{Module}', schema '{Schema}', prefetch {Prefetch}, max concurrency {MaxConcurrency}).")]
    public static partial void ConsumerStarted(
        ILogger logger,
        string queue,
        string module,
        string schema,
        ushort prefetch,
        int maxConcurrency);

    [LoggerMessage(
        EventId = 3202,
        Level = LogLevel.Warning,
        Message = "RabbitMQ consumer channel closed for queue '{Queue}' (reply {ReplyCode}: {ReplyText}); scheduling single-owner recovery in {BackoffMs:F0} ms.")]
    public static partial void ConsumerChannelClosed(
        ILogger logger,
        string queue,
        ushort replyCode,
        string replyText,
        double backoffMs);

    [LoggerMessage(
        EventId = 3203,
        Level = LogLevel.Warning,
        Message = "RabbitMQ consumer failed to start or recover queue '{Queue}'; retrying in {BackoffMs:F0} ms.")]
    public static partial void ConsumerRecoveryError(
        ILogger logger,
        Exception exception,
        string queue,
        double backoffMs);

    [LoggerMessage(
        EventId = 3204,
        Level = LogLevel.Debug,
        Message = "Skipped legitimate duplicate event '{EventId}' (type '{EventType}') on queue '{Queue}' via schema '{Schema}' inbox gate.")]
    public static partial void DuplicateSkipped(
        ILogger logger,
        Guid eventId,
        string eventType,
        string queue,
        string schema);

    [LoggerMessage(
        EventId = 3205,
        Level = LogLevel.Debug,
        Message = "Committed event '{EventId}' (type '{EventType}') on queue '{Queue}' in schema '{Schema}' (attempt {Attempt}).")]
    public static partial void EventCommitted(
        ILogger logger,
        Guid eventId,
        string eventType,
        string queue,
        string schema,
        int attempt);

    [LoggerMessage(
        EventId = 3206,
        Level = LogLevel.Warning,
        Message = "Routed failed delivery (event '{EventId}', type '{EventType}', queue '{Queue}') to retry stage '{RetryStage}' (next retry count {NextRetryCount}).")]
    public static partial void RoutedToRetry(
        ILogger logger,
        Exception exception,
        string eventId,
        string eventType,
        string queue,
        string retryStage,
        int nextRetryCount);

    [LoggerMessage(
        EventId = 3207,
        Level = LogLevel.Error,
        Message = "Routed poison/exhausted delivery (event '{EventId}', type '{EventType}', queue '{Queue}') to DLQ (reason '{Reason}', retry count {RetryCount}).")]
    public static partial void RoutedToDlq(
        ILogger logger,
        Exception? exception,
        string eventId,
        string eventType,
        string queue,
        string reason,
        int retryCount);

    [LoggerMessage(
        EventId = 3208,
        Level = LogLevel.Error,
        Message = "Failed to confirm retry/DLQ transfer for queue '{Queue}' (target '{Target}'); requeuing original delivery after {BackoffMs:F0} ms backoff.")]
    public static partial void TransferPublishFailed(
        ILogger logger,
        Exception exception,
        string queue,
        string target,
        double backoffMs);

    [LoggerMessage(
        EventId = 3209,
        Level = LogLevel.Warning,
        Message = "Transport ACK failed after PostgreSQL commit for event '{EventId}' on queue '{Queue}'; broker redelivery will be deduplicated by inbox.")]
    public static partial void AckFailedAfterCommit(
        ILogger logger,
        Exception exception,
        Guid eventId,
        string queue);

    [LoggerMessage(
        EventId = 3210,
        Level = LogLevel.Warning,
        Message = "Consumer host shutdown cancelled in-flight delivery on queue '{Queue}'; transaction rolled back and delivery requeued.")]
    public static partial void DeliveryCancelledByShutdown(
        ILogger logger,
        string queue);

    [LoggerMessage(
        EventId = 3211,
        Level = LogLevel.Warning,
        Message = "Graceful drain timed out after {TimeoutMs:F0} ms for queue '{Queue}' with {RemainingCount} in-flight delivery(ies); cancelling outstanding work and closing channel.")]
    public static partial void GracefulDrainTimedOut(
        ILogger logger,
        string queue,
        double timeoutMs,
        int remainingCount);

    [LoggerMessage(
        EventId = 3212,
        Level = LogLevel.Warning,
        Message = "Ambiguous PostgreSQL commit outcome for event '{EventId}' on queue '{Queue}' in schema '{Schema}'; verifying authoritative database state on a fresh connection.")]
    public static partial void CommitOutcomeUnknown(
        ILogger logger,
        Exception exception,
        Guid eventId,
        string queue,
        string schema);

    [LoggerMessage(
        EventId = 3213,
        Level = LogLevel.Information,
        Message = "Verified committed inbox record for event '{EventId}' on queue '{Queue}' after ambiguous commit; acknowledging delivery without consuming retry budget.")]
    public static partial void CommitOutcomeVerified(
        ILogger logger,
        Guid eventId,
        string queue);

    [LoggerMessage(
        EventId = 3214,
        Level = LogLevel.Warning,
        Message = "Fresh-connection verification for ambiguous commit of event '{EventId}' on queue '{Queue}' could not confirm commit ({Reason}); requeuing without consuming retry budget.")]
    public static partial void CommitOutcomeUnverifiedRequeue(
        ILogger logger,
        Exception? exception,
        Guid eventId,
        string queue,
        string reason);

    [LoggerMessage(
        EventId = 3215,
        Level = LogLevel.Critical,
        Message = "CRITICAL invariant/infrastructure failure ({Reason}) on queue '{Queue}' for event '{EventId}': {Details}. Requeuing message and suspending queue consumer to prevent DLQ drain.")]
    public static partial void CriticalInfrastructureFailureSuspendingQueue(
        ILogger logger,
        Exception exception,
        string reason,
        string queue,
        string eventId,
        string details);

    [LoggerMessage(
        EventId = 3216,
        Level = LogLevel.Warning,
        Message = "Broker cancelled consumer tag '{ConsumerTag}' on queue '{Queue}'; disposing channel and triggering single-owner recovery.")]
    public static partial void BrokerCancelledConsumer(
        ILogger logger,
        string consumerTag,
        string queue);

    [LoggerMessage(
        EventId = 3217,
        Level = LogLevel.Warning,
        Message = "Transport ACK failed after confirmed retry/DLQ transfer to '{Target}' for event '{EventId}' on queue '{Queue}'; broker redelivery will be deduplicated by inbox.")]
    public static partial void AckFailedAfterConfirmedTransfer(
        ILogger logger,
        Exception exception,
        string target,
        string eventId,
        string queue);

    [LoggerMessage(
        EventId = 3218,
        Level = LogLevel.Warning,
        Message = "Post-commit consumer callback failed after database commit for event '{EventId}'; continuing without rollback.")]
    public static partial void PostCommitActionFailed(
        ILogger logger,
        Exception exception,
        Guid eventId);
}
