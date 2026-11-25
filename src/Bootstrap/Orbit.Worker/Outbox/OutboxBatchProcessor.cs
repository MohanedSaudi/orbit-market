using System.Data;
using System.Data.Common;
using System.Diagnostics;

using Dapper;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;

namespace Orbit.Worker.Outbox;

/// <summary>Outcome summary of one transactional outbox poll batch.</summary>
public sealed record OutboxBatchResult(
    int FetchedCount,
    int PublishedCount,
    int IndividualFailureCount,
    bool BrokerFailureOccurred,
    bool BatchBudgetExhausted);

/// <summary>
/// Polls a single module schema's <c>outbox_messages</c> table using <c>FOR UPDATE SKIP LOCKED</c>,
/// publishes each message with broker confirms, and marks <c>processed_at</c> only after confirmation.
/// Delivery semantics are at-least-once: if RabbitMQ confirms and the subsequent PostgreSQL commit fails,
/// the row stays unprocessed and will be redelivered with the exact same <c>EventId</c> for downstream inbox deduplication.
/// </summary>
public sealed class OutboxBatchProcessor
{
    private const int MaxErrorLength = 2000;

    private readonly IPublishEndpoint _publishEndpoint;
    private readonly OutboxPublisherOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<OutboxBatchProcessor> _logger;

    public OutboxBatchProcessor(
        IPublishEndpoint publishEndpoint,
        OutboxPublisherOptions options,
        TimeProvider timeProvider,
        ILogger<OutboxBatchProcessor> logger)
    {
        ArgumentNullException.ThrowIfNull(publishEndpoint);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        options.Validate();

        _publishEndpoint = publishEndpoint;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<OutboxBatchResult> ProcessBatchAsync(
        OutboxSchemaRegistration registration,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(registration);

        using Activity? activity = MessagingTelemetry.ActivitySource.StartActivity("outbox.process_batch");
        activity?.SetTag("orbit.messaging.module", registration.Module);
        activity?.SetTag("orbit.db.schema", registration.Schema);

        long batchStart = _timeProvider.GetTimestamp();

        await using DbConnection connection = await registration.ConnectionFactory
            .OpenWriteConnectionAsync(cancellationToken)
            .ConfigureAwait(false);
        await using DbTransaction transaction = await connection
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);

        string selectSql = $"""
            SELECT event_id AS EventId,
                   type AS Type,
                   version AS Version,
                   occurred_at AS OccurredAt,
                   correlation_id AS CorrelationId,
                   causation_id AS CausationId,
                   trace_parent AS TraceParent,
                   aggregate_id AS AggregateId,
                   aggregate_version AS AggregateVersion,
                   payload AS Payload
            FROM "{registration.Schema}".outbox_messages
            WHERE processed_at IS NULL
            ORDER BY occurred_at, event_id
            LIMIT @BatchSize
            FOR UPDATE SKIP LOCKED;
            """;

        string markProcessedSql = $"""
            UPDATE "{registration.Schema}".outbox_messages
            SET processed_at = @ProcessedAt,
                error = NULL
            WHERE event_id = @EventId;
            """;

        string recordErrorSql = $"""
            UPDATE "{registration.Schema}".outbox_messages
            SET error = @Error
            WHERE event_id = @EventId;
            """;

        List<OutboxRow> rows = (await connection.QueryAsync<OutboxRow>(
            new CommandDefinition(
                selectSql,
                new { _options.BatchSize },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false)).AsList();

        if (rows.Count == 0)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new OutboxBatchResult(0, 0, 0, false, false);
        }

        int publishedCount = 0;
        int individualFailureCount = 0;
        bool brokerFailureOccurred = false;
        bool batchBudgetExhausted = false;

        foreach (OutboxRow row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (_timeProvider.GetElapsedTime(batchStart) >= _options.MaxBatchDuration)
            {
                batchBudgetExhausted = true;
                OutboxWorkerLog.BatchDurationBudgetReached(_logger, registration.Schema, publishedCount, rows.Count);
                break;
            }

            IntegrationEventEnvelope envelope;
            try
            {
                envelope = IntegrationEventEnvelope.Create(
                    eventId: row.EventId,
                    type: row.Type,
                    version: row.Version,
                    occurredAt: row.OccurredAt,
                    correlationId: row.CorrelationId,
                    causationId: row.CausationId,
                    traceParent: row.TraceParent,
                    aggregateId: row.AggregateId,
                    aggregateVersion: row.AggregateVersion,
                    payload: row.Payload);
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException)
            {
                individualFailureCount++;
                await RecordRowErrorAsync(connection, transaction, recordErrorSql, row.EventId, ex, cancellationToken).ConfigureAwait(false);
                RecordRowFailureMetric(registration.Module, "invalid_envelope");
                OutboxWorkerLog.IndividualRowFailed(_logger, ex, row.EventId, registration.Schema, "invalid_envelope");
                continue;
            }

            try
            {
                await _publishEndpoint.PublishEnvelopeAsync(
                    envelope,
                    registration.Module,
                    routingKey: null,
                    cancellationToken).ConfigureAwait(false);

                await connection.ExecuteAsync(
                    new CommandDefinition(
                        markProcessedSql,
                        new { EventId = row.EventId, ProcessedAt = _timeProvider.GetUtcNow() },
                        transaction: transaction,
                        cancellationToken: cancellationToken)).ConfigureAwait(false);

                publishedCount++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                activity?.SetStatus(ActivityStatusCode.Error, "Cancelled");
                throw;
            }
            catch (MessagePublishException ex) when (!ex.IsBrokerWideFailure)
            {
                individualFailureCount++;
                await RecordRowErrorAsync(connection, transaction, recordErrorSql, row.EventId, ex, cancellationToken).ConfigureAwait(false);
                RecordRowFailureMetric(registration.Module, ex.GetType().Name);
                OutboxWorkerLog.IndividualRowFailed(_logger, ex, row.EventId, registration.Schema, ex.GetType().Name);
            }
            catch (Exception ex) when (ex is MessagePublishException { IsBrokerWideFailure: true } or TimeoutException or IOException)
            {
                brokerFailureOccurred = true;
                await RecordRowErrorAsync(connection, transaction, recordErrorSql, row.EventId, ex, cancellationToken).ConfigureAwait(false);
                RecordRowFailureMetric(registration.Module, ex.GetType().Name);
                OutboxWorkerLog.BrokerFailureStoppingBatch(_logger, ex, row.EventId, registration.Schema, publishedCount);
                break;
            }
        }

        // Commit previously confirmed rows (and any recorded errors) so confirmed messages are not re-published unnecessarily.
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        MessagingTelemetry.OutboxBatchesProcessed.Add(
            1,
            new KeyValuePair<string, object?>("orbit.messaging.module", registration.Module));

        activity?.SetTag("orbit.outbox.fetched", rows.Count);
        activity?.SetTag("orbit.outbox.published", publishedCount);
        activity?.SetTag("orbit.outbox.individual_failures", individualFailureCount);
        activity?.SetTag("orbit.outbox.broker_failure", brokerFailureOccurred);

        return new OutboxBatchResult(
            FetchedCount: rows.Count,
            PublishedCount: publishedCount,
            IndividualFailureCount: individualFailureCount,
            BrokerFailureOccurred: brokerFailureOccurred,
            BatchBudgetExhausted: batchBudgetExhausted);
    }

    private static async Task RecordRowErrorAsync(
        DbConnection connection,
        DbTransaction transaction,
        string recordErrorSql,
        Guid eventId,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (connection.State != ConnectionState.Open)
        {
            return;
        }

        string formattedError = FormatError(exception);
        await connection.ExecuteAsync(
            new CommandDefinition(
                recordErrorSql,
                new { EventId = eventId, Error = formattedError },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private static string FormatError(Exception exception)
    {
        string raw = $"{exception.GetType().Name}: {exception.Message}";
        return raw.Length <= MaxErrorLength ? raw : raw[..MaxErrorLength];
    }

    private static void RecordRowFailureMetric(string module, string reason) =>
        MessagingTelemetry.OutboxRowFailures.Add(
            1,
            new KeyValuePair<string, object?>("orbit.messaging.module", module),
            new KeyValuePair<string, object?>("orbit.messaging.failure_kind", reason));

    private sealed class OutboxRow
    {
        public Guid EventId { get; init; }

        public string Type { get; init; } = string.Empty;

        public int Version { get; init; }

        public DateTimeOffset OccurredAt { get; init; }

        public string? CorrelationId { get; init; }

        public string? CausationId { get; init; }

        public string? TraceParent { get; init; }

        public string AggregateId { get; init; } = string.Empty;

        public long AggregateVersion { get; init; }

        public string Payload { get; init; } = string.Empty;
    }
}

internal static partial class OutboxWorkerLog
{
    [LoggerMessage(
        EventId = 3101,
        Level = LogLevel.Warning,
        Message = "Outbox batch duration budget reached for schema '{Schema}' after publishing {PublishedCount} of {FetchedCount} row(s).")]
    public static partial void BatchDurationBudgetReached(ILogger logger, string schema, int publishedCount, int fetchedCount);

    [LoggerMessage(
        EventId = 3102,
        Level = LogLevel.Warning,
        Message = "Individual outbox row '{EventId}' in schema '{Schema}' failed ({FailureKind}); row kept unprocessed and batch continues.")]
    public static partial void IndividualRowFailed(ILogger logger, Exception exception, Guid eventId, string schema, string failureKind);

    [LoggerMessage(
        EventId = 3103,
        Level = LogLevel.Warning,
        Message = "Broker-wide failure on outbox row '{EventId}' in schema '{Schema}'; committing {PublishedCount} confirmed row(s) and applying schema backoff.")]
    public static partial void BrokerFailureStoppingBatch(ILogger logger, Exception exception, Guid eventId, string schema, int publishedCount);

    [LoggerMessage(
        EventId = 3104,
        Level = LogLevel.Warning,
        Message = "Outbox schema '{Schema}' entering backoff for {DelayMs:F0} ms (attempt {Attempt}).")]
    public static partial void SchemaBackoffScheduled(ILogger logger, string schema, double delayMs, int attempt);

    [LoggerMessage(
        EventId = 3105,
        Level = LogLevel.Error,
        Message = "Unexpected error polling outbox schema '{Schema}'; applying schema backoff.")]
    public static partial void UnexpectedSchemaPollError(ILogger logger, Exception exception, string schema);
}
