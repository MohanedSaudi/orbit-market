using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

namespace Orbit.Worker.Jobs;

/// <summary>
/// OpenTelemetry activity source and meter constants for Orbit Hangfire job instrumentation.
/// </summary>
public static class JobTelemetry
{
    public const string ActivitySourceName = "Orbit.Jobs";

    public const string MeterName = "Orbit.Jobs";

    public const string JobsExecutedCounterName = "orbit.jobs.executed";

    public const string JobsFailedCounterName = "orbit.jobs.failed";

    public const string JobDurationHistogramName = "orbit.jobs.duration";

    public const string OutboxCleanupDeletedCounterName = "orbit.outbox.cleanup.deleted";

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);

    private static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> JobsExecuted = Meter.CreateCounter<long>(
        JobsExecutedCounterName,
        unit: "{job}",
        description: "Number of background job executions that completed.");

    public static readonly Counter<long> JobsFailed = Meter.CreateCounter<long>(
        JobsFailedCounterName,
        unit: "{job}",
        description: "Number of background job executions that failed.");

    public static readonly Histogram<double> JobDurationMs = Meter.CreateHistogram<double>(
        JobDurationHistogramName,
        unit: "ms",
        description: "Duration of background job executions in milliseconds.");

    public static readonly Counter<long> OutboxCleanupDeleted = Meter.CreateCounter<long>(
        OutboxCleanupDeletedCounterName,
        unit: "{row}",
        description: "Number of processed outbox rows deleted by OutboxCleanupJob.");
}

internal static partial class JobWorkerLog
{
    [LoggerMessage(
        EventId = 3201,
        Level = LogLevel.Information,
        Message = "Starting background job '{JobName}' (ExecutionId '{ExecutionId}').")]
    public static partial void JobStarted(ILogger logger, string jobName, string executionId);

    [LoggerMessage(
        EventId = 3202,
        Level = LogLevel.Information,
        Message = "Completed background job '{JobName}' (ExecutionId '{ExecutionId}') in {DurationMs:F1} ms.")]
    public static partial void JobCompleted(ILogger logger, string jobName, string executionId, double durationMs);

    [LoggerMessage(
        EventId = 3203,
        Level = LogLevel.Information,
        Message = "Skipping duplicate or in-flight execution of job '{JobName}' (ExecutionId '{ExecutionId}', ClaimResult '{ClaimResult}').")]
    public static partial void JobSkippedDuplicate(ILogger logger, string jobName, string executionId, JobExecutionClaimResult claimResult);

    [LoggerMessage(
        EventId = 3204,
        Level = LogLevel.Error,
        Message = "Background job '{JobName}' (ExecutionId '{ExecutionId}', Retryable '{Retryable}') failed after {DurationMs:F1} ms.")]
    public static partial void JobFailed(ILogger logger, Exception exception, string jobName, string executionId, bool retryable, double durationMs);

    [LoggerMessage(
        EventId = 3205,
        Level = LogLevel.Information,
        Message = "Outbox cleanup deleted {DeletedCount} processed row(s) across {ChunksExecuted} chunk(s) in schema '{Schema}' older than {CutoffUtc}.")]
    public static partial void OutboxCleanupSchemaCompleted(ILogger logger, string schema, int deletedCount, int chunksExecuted, DateTimeOffset cutoffUtc);

    [LoggerMessage(
        EventId = 3206,
        Level = LogLevel.Information,
        Message = "Outbox cleanup completed: deleted {TotalDeleted} processed row(s) across {ChunksExecuted} chunk(s).")]
    public static partial void OutboxCleanupCompleted(ILogger logger, int totalDeleted, int chunksExecuted);
}
