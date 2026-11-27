using System.Collections.Concurrent;
using System.Diagnostics;

using Dapper;

using Hangfire.Client;
using Hangfire.Common;
using Hangfire.Server;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Npgsql;

using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;

namespace Orbit.Worker.Jobs;

public enum OrbitJobRunOutcome
{
    Succeeded,
    SkippedDuplicate,
    FailedNonRetryable
}

public sealed record OrbitJobRunResult(
    OrbitJobRunOutcome Outcome,
    string JobName,
    string ExecutionId,
    string? TraceId);

public enum JobExecutionClaimResult
{
    Acquired,
    AlreadyCompleted,
    AlreadyInProgress
}

/// <summary>Persistence abstraction preventing duplicate execution of the same job execution identity.</summary>
public interface IJobIdempotencyStore
{
    Task<JobExecutionClaimResult> TryAcquireAsync(
        string jobName,
        string executionId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    Task MarkSucceededAsync(
        string jobName,
        string executionId,
        DateTimeOffset completedAtUtc,
        CancellationToken cancellationToken);

    Task MarkFailedTerminalAsync(
        string jobName,
        string executionId,
        DateTimeOffset completedAtUtc,
        string failureReason,
        CancellationToken cancellationToken);

    Task ReleaseAsync(
        string jobName,
        string executionId,
        CancellationToken cancellationToken);
}

internal sealed class InMemoryJobIdempotencyStore(TimeSpan? leaseDuration = null) : IJobIdempotencyStore
{
    private enum EntryState
    {
        InProgress,
        Completed
    }

    private sealed record Entry(EntryState State, DateTimeOffset StartedAtUtc);

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly TimeSpan _leaseDuration = leaseDuration ?? TimeSpan.FromMinutes(30);

    public Task<JobExecutionClaimResult> TryAcquireAsync(
        string jobName,
        string executionId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string key = BuildKey(jobName, executionId);

        while (true)
        {
            if (_entries.TryAdd(key, new Entry(EntryState.InProgress, nowUtc)))
            {
                return Task.FromResult(JobExecutionClaimResult.Acquired);
            }

            if (!_entries.TryGetValue(key, out Entry? existing))
            {
                continue;
            }

            if (existing.State == EntryState.Completed)
            {
                return Task.FromResult(JobExecutionClaimResult.AlreadyCompleted);
            }

            if (nowUtc - existing.StartedAtUtc < _leaseDuration)
            {
                return Task.FromResult(JobExecutionClaimResult.AlreadyInProgress);
            }

            if (_entries.TryUpdate(key, new Entry(EntryState.InProgress, nowUtc), existing))
            {
                return Task.FromResult(JobExecutionClaimResult.Acquired);
            }
        }
    }

    public Task MarkSucceededAsync(
        string jobName,
        string executionId,
        DateTimeOffset completedAtUtc,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _entries[BuildKey(jobName, executionId)] = new Entry(EntryState.Completed, completedAtUtc);
        return Task.CompletedTask;
    }

    public Task MarkFailedTerminalAsync(
        string jobName,
        string executionId,
        DateTimeOffset completedAtUtc,
        string failureReason,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _entries[BuildKey(jobName, executionId)] = new Entry(EntryState.Completed, completedAtUtc);
        return Task.CompletedTask;
    }

    public Task ReleaseAsync(string jobName, string executionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _entries.TryRemove(BuildKey(jobName, executionId), out _);
        return Task.CompletedTask;
    }

    private static string BuildKey(string jobName, string executionId) => $"{jobName}::{executionId}";
}

internal sealed class PostgresJobIdempotencyStore : IJobIdempotencyStore, IAsyncDisposable, IDisposable
{
    private const int MaxErrorLength = 2000;

    private readonly NpgsqlDataSource _dataSource;
    private readonly string _schema;
    private readonly TimeSpan _leaseDuration;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private volatile bool _initialized;

    public PostgresJobIdempotencyStore(
        string connectionString,
        string schemaName,
        TimeSpan leaseDuration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        if (leaseDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(leaseDuration), "LeaseDuration must be greater than zero.");
        }

        _schema = MessagingIdentifiers.ValidateSchemaName(schemaName);
        _leaseDuration = leaseDuration;
        _dataSource = NpgsqlDataSource.Create(connectionString);
    }

    public async Task<JobExecutionClaimResult> TryAcquireAsync(
        string jobName,
        string executionId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await using NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        string insertSql = $"""
            INSERT INTO "{_schema}".orbit_job_executions
                (job_name, execution_id, status, started_at)
            VALUES
                (@JobName, @ExecutionId, 'in_progress', @NowUtc)
            ON CONFLICT (job_name, execution_id) DO NOTHING;
            """;

        int inserted = await conn.ExecuteAsync(
            new CommandDefinition(
                insertSql,
                new { JobName = jobName, ExecutionId = executionId, NowUtc = nowUtc },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        if (inserted == 1)
        {
            return JobExecutionClaimResult.Acquired;
        }

        DateTimeOffset staleCutoffUtc = nowUtc - _leaseDuration;
        string reclaimSql = $"""
            UPDATE "{_schema}".orbit_job_executions
            SET started_at = @NowUtc
            WHERE job_name = @JobName
              AND execution_id = @ExecutionId
              AND status = 'in_progress'
              AND started_at <= @StaleCutoffUtc;
            """;

        int reclaimed = await conn.ExecuteAsync(
            new CommandDefinition(
                reclaimSql,
                new { JobName = jobName, ExecutionId = executionId, NowUtc = nowUtc, StaleCutoffUtc = staleCutoffUtc },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        if (reclaimed == 1)
        {
            return JobExecutionClaimResult.Acquired;
        }

        string statusSql = $"""
            SELECT status
            FROM "{_schema}".orbit_job_executions
            WHERE job_name = @JobName
              AND execution_id = @ExecutionId;
            """;

        string? status = await conn.QuerySingleOrDefaultAsync<string>(
            new CommandDefinition(
                statusSql,
                new { JobName = jobName, ExecutionId = executionId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return status switch
        {
            "in_progress" => JobExecutionClaimResult.AlreadyInProgress,
            null => await TryAcquireAsync(jobName, executionId, nowUtc, cancellationToken).ConfigureAwait(false),
            _ => JobExecutionClaimResult.AlreadyCompleted
        };
    }

    public async Task MarkSucceededAsync(
        string jobName,
        string executionId,
        DateTimeOffset completedAtUtc,
        CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await using NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        string sql = $"""
            UPDATE "{_schema}".orbit_job_executions
            SET status = 'succeeded',
                completed_at = @CompletedAtUtc,
                error = NULL
            WHERE job_name = @JobName
              AND execution_id = @ExecutionId;
            """;

        await conn.ExecuteAsync(
            new CommandDefinition(
                sql,
                new { JobName = jobName, ExecutionId = executionId, CompletedAtUtc = completedAtUtc },
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task MarkFailedTerminalAsync(
        string jobName,
        string executionId,
        DateTimeOffset completedAtUtc,
        string failureReason,
        CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await using NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        string boundedError = failureReason.Length <= MaxErrorLength ? failureReason : failureReason[..MaxErrorLength];
        string sql = $"""
            UPDATE "{_schema}".orbit_job_executions
            SET status = 'failed_terminal',
                completed_at = @CompletedAtUtc,
                error = @Error
            WHERE job_name = @JobName
              AND execution_id = @ExecutionId;
            """;

        await conn.ExecuteAsync(
            new CommandDefinition(
                sql,
                new { JobName = jobName, ExecutionId = executionId, CompletedAtUtc = completedAtUtc, Error = boundedError },
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task ReleaseAsync(string jobName, string executionId, CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await using NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        string sql = $"""
            DELETE FROM "{_schema}".orbit_job_executions
            WHERE job_name = @JobName
              AND execution_id = @ExecutionId
              AND status = 'in_progress';
            """;

        await conn.ExecuteAsync(
            new CommandDefinition(
                sql,
                new { JobName = jobName, ExecutionId = executionId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private async Task EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        if (_initialized)
        {
            return;
        }

        await _initLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized)
            {
                return;
            }

            await using NpgsqlConnection conn = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            string ddl = $"""
                CREATE SCHEMA IF NOT EXISTS "{_schema}";
                CREATE TABLE IF NOT EXISTS "{_schema}".orbit_job_executions (
                    job_name varchar(128) NOT NULL,
                    execution_id varchar(128) NOT NULL,
                    status varchar(32) NOT NULL,
                    started_at timestamptz NOT NULL,
                    completed_at timestamptz NULL,
                    error text NULL,
                    PRIMARY KEY (job_name, execution_id)
                );
                """;

            await conn.ExecuteAsync(new CommandDefinition(ddl, cancellationToken: cancellationToken)).ConfigureAwait(false);
            _initialized = true;
        }
        finally
        {
            _initLock.Release();
        }
    }

    public void Dispose()
    {
        _initLock.Dispose();
        _dataSource.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        _initLock.Dispose();
        await _dataSource.DisposeAsync().ConfigureAwait(false);
    }
}

/// <summary>
/// Captures W3C <c>traceparent</c> and <c>tracestate</c> when Hangfire jobs are created so
/// background execution links back to the enqueuing span.
/// </summary>
internal sealed class TraceContextJobFilter : JobFilterAttribute, IClientFilter
{
    public const string TraceParentParameter = "OrbitTraceParent";
    public const string TraceStateParameter = "OrbitTraceState";

    public void OnCreating(CreatingContext context)
    {
        Activity? current = Activity.Current;
        if (current is null || string.IsNullOrWhiteSpace(current.Id))
        {
            return;
        }

        context.SetJobParameter(TraceParentParameter, current.Id);
        if (!string.IsNullOrWhiteSpace(current.TraceStateString))
        {
            context.SetJobParameter(TraceStateParameter, current.TraceStateString);
        }
    }

    public void OnCreated(CreatedContext context)
    {
    }
}

/// <summary>
/// Executes <see cref="IOrbitJob"/> instances idempotently with W3C OpenTelemetry trace propagation,
/// job duration/outcome metrics, and retryable vs. non-retryable failure separation.
/// </summary>
public sealed class OrbitJobRunner
{
    private readonly IJobIdempotencyStore _idempotencyStore;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<OrbitJobRunner> _logger;
    private readonly IServiceScopeFactory? _scopeFactory;

    public OrbitJobRunner(
        IJobIdempotencyStore idempotencyStore,
        TimeProvider timeProvider,
        ILogger<OrbitJobRunner> logger,
        IServiceScopeFactory? scopeFactory = null)
    {
        ArgumentNullException.ThrowIfNull(idempotencyStore);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _idempotencyStore = idempotencyStore;
        _timeProvider = timeProvider;
        _logger = logger;
        _scopeFactory = scopeFactory;
    }

    /// <summary>Hangfire entry point resolving a registered <see cref="IOrbitJob"/> by <paramref name="jobName"/> in a fresh DI scope.</summary>
    public async Task<OrbitJobRunResult> RunRegisteredJobAsync(
        string jobName,
        PerformContext? performContext,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobName);

        if (_scopeFactory is null)
        {
            throw new InvalidOperationException("IServiceScopeFactory is required to resolve Hangfire jobs from DI.");
        }

        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        IOrbitJob job = scope.ServiceProvider
            .GetServices<IOrbitJob>()
            .FirstOrDefault(candidate => string.Equals(candidate.JobName, jobName, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"No registered IOrbitJob found with JobName '{jobName}'.");

        string? executionId = performContext?.BackgroundJob?.Id;
        string? traceParent = performContext?.GetJobParameter<string>(TraceContextJobFilter.TraceParentParameter);
        string? traceState = performContext?.GetJobParameter<string>(TraceContextJobFilter.TraceStateParameter);

        return await RunAsync(job, executionId, traceParent, traceState, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Runs <paramref name="job"/> with idempotency protection and W3C trace context propagation.</summary>
    public async Task<OrbitJobRunResult> RunAsync(
        IOrbitJob job,
        string? executionId = null,
        string? traceParent = null,
        string? traceState = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentException.ThrowIfNullOrWhiteSpace(job.JobName);

        string effectiveExecutionId = string.IsNullOrWhiteSpace(executionId)
            ? StronglyTypedId.NewGuid(_timeProvider).ToString("N")
            : executionId;

        using Activity? activity = StartJobActivity(job.JobName, effectiveExecutionId, traceParent, traceState);
        string? traceId = activity?.TraceId.ToHexString();

        DateTimeOffset startedAtUtc = _timeProvider.GetUtcNow();
        long startTimestamp = _timeProvider.GetTimestamp();

        JobExecutionClaimResult claim = await _idempotencyStore
            .TryAcquireAsync(job.JobName, effectiveExecutionId, startedAtUtc, cancellationToken)
            .ConfigureAwait(false);

        if (claim != JobExecutionClaimResult.Acquired)
        {
            activity?.SetTag("orbit.job.idempotent_skipped", true);
            JobWorkerLog.JobSkippedDuplicate(_logger, job.JobName, effectiveExecutionId, claim);
            return new OrbitJobRunResult(OrbitJobRunOutcome.SkippedDuplicate, job.JobName, effectiveExecutionId, traceId);
        }

        activity?.SetTag("orbit.job.idempotent_skipped", false);
        JobWorkerLog.JobStarted(_logger, job.JobName, effectiveExecutionId);

        try
        {
            var jobContext = new OrbitJobContext(
                job.JobName,
                effectiveExecutionId,
                activity?.Id ?? traceParent,
                activity?.TraceStateString ?? traceState,
                startedAtUtc);

            await job.ExecuteAsync(jobContext, cancellationToken).ConfigureAwait(false);

            DateTimeOffset completedAtUtc = _timeProvider.GetUtcNow();
            await _idempotencyStore
                .MarkSucceededAsync(job.JobName, effectiveExecutionId, completedAtUtc, cancellationToken)
                .ConfigureAwait(false);

            double durationMs = _timeProvider.GetElapsedTime(startTimestamp).TotalMilliseconds;
            RecordSuccessMetrics(job.JobName, durationMs);
            JobWorkerLog.JobCompleted(_logger, job.JobName, effectiveExecutionId, durationMs);

            return new OrbitJobRunResult(OrbitJobRunOutcome.Succeeded, job.JobName, effectiveExecutionId, traceId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            activity?.SetStatus(ActivityStatusCode.Error, "Cancelled");
            await _idempotencyStore
                .ReleaseAsync(job.JobName, effectiveExecutionId, CancellationToken.None)
                .ConfigureAwait(false);
            throw;
        }
        catch (NonRetryableJobException ex)
        {
            double durationMs = _timeProvider.GetElapsedTime(startTimestamp).TotalMilliseconds;
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);

            await _idempotencyStore
                .MarkFailedTerminalAsync(
                    job.JobName,
                    effectiveExecutionId,
                    _timeProvider.GetUtcNow(),
                    $"{ex.GetType().Name}: {ex.Message}",
                    CancellationToken.None)
                .ConfigureAwait(false);

            RecordFailureMetrics(job.JobName, retryable: false, durationMs);
            JobWorkerLog.JobFailed(_logger, ex, job.JobName, effectiveExecutionId, retryable: false, durationMs);

            return new OrbitJobRunResult(OrbitJobRunOutcome.FailedNonRetryable, job.JobName, effectiveExecutionId, traceId);
        }
        catch (Exception ex)
        {
            double durationMs = _timeProvider.GetElapsedTime(startTimestamp).TotalMilliseconds;
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);

            await _idempotencyStore
                .ReleaseAsync(job.JobName, effectiveExecutionId, CancellationToken.None)
                .ConfigureAwait(false);

            RecordFailureMetrics(job.JobName, retryable: true, durationMs);
            JobWorkerLog.JobFailed(_logger, ex, job.JobName, effectiveExecutionId, retryable: true, durationMs);
            throw;
        }
    }

    private static Activity? StartJobActivity(
        string jobName,
        string executionId,
        string? traceParent,
        string? traceState)
    {
        Activity? activity;
        if (!string.IsNullOrWhiteSpace(traceParent) &&
            ActivityContext.TryParse(traceParent, traceState, out ActivityContext parentContext))
        {
            activity = JobTelemetry.ActivitySource.StartActivity(
                $"job.{jobName}",
                ActivityKind.Internal,
                parentContext);
        }
        else
        {
            activity = JobTelemetry.ActivitySource.StartActivity(
                $"job.{jobName}",
                ActivityKind.Internal);
        }

        activity?.SetTag("orbit.job.name", jobName);
        activity?.SetTag("orbit.job.execution_id", executionId);
        return activity;
    }

    private static void RecordSuccessMetrics(string jobName, double durationMs)
    {
        var jobTag = new KeyValuePair<string, object?>("orbit.job.name", jobName);
        JobTelemetry.JobsExecuted.Add(1, jobTag);
        JobTelemetry.JobDurationMs.Record(durationMs, jobTag, new KeyValuePair<string, object?>("orbit.job.outcome", "succeeded"));
    }

    private static void RecordFailureMetrics(string jobName, bool retryable, double durationMs)
    {
        var jobTag = new KeyValuePair<string, object?>("orbit.job.name", jobName);
        JobTelemetry.JobsFailed.Add(1, jobTag, new KeyValuePair<string, object?>("orbit.job.retryable", retryable));
        JobTelemetry.JobDurationMs.Record(durationMs, jobTag, new KeyValuePair<string, object?>("orbit.job.outcome", retryable ? "failed_retryable" : "failed_terminal"));
    }
}
