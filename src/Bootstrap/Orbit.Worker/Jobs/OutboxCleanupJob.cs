using System.Data;
using System.Data.Common;
using System.Diagnostics;

using Dapper;

using Microsoft.Extensions.Logging;

using Orbit.Worker.Outbox;

namespace Orbit.Worker.Jobs;

/// <summary>Outcome summary across all module outbox schemas for one cleanup run.</summary>
public sealed record OutboxCleanupResult(
    int TotalDeleted,
    int ChunksExecuted,
    IReadOnlyDictionary<string, int> DeletedBySchema);

/// <summary>
/// Recurring maintenance job that deletes processed outbox rows older than the configured retention period
/// (default 7 days) across all registered <see cref="OutboxSchemaRegistration"/> schemas in bounded
/// <c>FOR UPDATE SKIP LOCKED</c> chunks. Never touches unprocessed rows (<c>processed_at IS NULL</c>).
/// </summary>
public sealed class OutboxCleanupJob : IOrbitJob
{
    private readonly IReadOnlyList<OutboxSchemaRegistration> _registrations;
    private readonly OutboxCleanupOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<OutboxCleanupJob> _logger;

    public OutboxCleanupJob(
        IEnumerable<OutboxSchemaRegistration> registrations,
        OutboxCleanupOptions options,
        TimeProvider timeProvider,
        ILogger<OutboxCleanupJob> logger)
    {
        ArgumentNullException.ThrowIfNull(registrations);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        options.Validate();

        _registrations = [.. registrations];
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public string JobName => OutboxCleanupOptions.DefaultJobId;

    public Task ExecuteAsync(OrbitJobContext context, CancellationToken cancellationToken) =>
        CleanupAsync(cancellationToken);

    public async Task<OutboxCleanupResult> CleanupAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset cutoffUtc = _timeProvider.GetUtcNow() - _options.RetentionPeriod;
        var deletedBySchema = new Dictionary<string, int>(StringComparer.Ordinal);
        int totalDeleted = 0;
        int totalChunks = 0;

        foreach (OutboxSchemaRegistration registration in _registrations)
        {
            cancellationToken.ThrowIfCancellationRequested();

            (int schemaDeleted, int schemaChunks) = await CleanupSchemaAsync(
                registration,
                cutoffUtc,
                cancellationToken).ConfigureAwait(false);

            deletedBySchema[registration.Schema] = schemaDeleted;
            totalDeleted += schemaDeleted;
            totalChunks += schemaChunks;
        }

        Activity.Current?.SetTag("orbit.outbox.cleanup.total_deleted", totalDeleted);
        Activity.Current?.SetTag("orbit.outbox.cleanup.chunks_executed", totalChunks);
        JobWorkerLog.OutboxCleanupCompleted(_logger, totalDeleted, totalChunks);

        return new OutboxCleanupResult(totalDeleted, totalChunks, deletedBySchema);
    }

    private async Task<(int Deleted, int Chunks)> CleanupSchemaAsync(
        OutboxSchemaRegistration registration,
        DateTimeOffset cutoffUtc,
        CancellationToken cancellationToken)
    {
        string deleteChunkSql = $"""
            WITH stale_batch AS (
                SELECT event_id
                FROM "{registration.Schema}".outbox_messages
                WHERE processed_at IS NOT NULL
                  AND processed_at < @CutoffUtc
                ORDER BY processed_at, event_id
                LIMIT @ChunkSize
                FOR UPDATE SKIP LOCKED
            )
            DELETE FROM "{registration.Schema}".outbox_messages AS target
            USING stale_batch
            WHERE target.event_id = stale_batch.event_id;
            """;

        int schemaDeleted = 0;
        int chunksExecuted = 0;

        for (int chunk = 0; chunk < _options.MaxChunksPerRun; chunk++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await using DbConnection connection = await registration.ConnectionFactory
                .OpenWriteConnectionAsync(cancellationToken)
                .ConfigureAwait(false);
            await using DbTransaction transaction = await connection
                .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
                .ConfigureAwait(false);

            int deletedInChunk = await connection.ExecuteAsync(
                new CommandDefinition(
                    deleteChunkSql,
                    new { CutoffUtc = cutoffUtc, _options.ChunkSize },
                    transaction: transaction,
                    cancellationToken: cancellationToken)).ConfigureAwait(false);

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

            chunksExecuted++;
            schemaDeleted += deletedInChunk;

            if (deletedInChunk > 0)
            {
                JobTelemetry.OutboxCleanupDeleted.Add(
                    deletedInChunk,
                    new KeyValuePair<string, object?>("orbit.messaging.module", registration.Module));
            }

            if (deletedInChunk < _options.ChunkSize)
            {
                break;
            }
        }

        JobWorkerLog.OutboxCleanupSchemaCompleted(_logger, registration.Schema, schemaDeleted, chunksExecuted, cutoffUtc);
        return (schemaDeleted, chunksExecuted);
    }
}
