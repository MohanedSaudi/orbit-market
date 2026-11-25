using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

namespace Orbit.BuildingBlocks.Infrastructure.Persistence;

/// <summary>OpenTelemetry source and meter names for shared persistence instrumentation.</summary>
public static class PersistenceTelemetry
{
    public const string ActivitySourceName = "Orbit.Persistence";

    public const string MeterName = "Orbit.Persistence";

    public const string OutboxEnqueuedCounterName = "orbit.persistence.outbox.enqueued";

    public const string ConcurrencyConflictCounterName = "orbit.persistence.concurrency.conflicts";

    internal static readonly ActivitySource ActivitySource = new(ActivitySourceName);

    private static readonly Meter Meter = new(MeterName);

    internal static readonly Counter<long> OutboxEnqueued = Meter.CreateCounter<long>(
        OutboxEnqueuedCounterName,
        unit: "{message}",
        description: "Number of outbox messages persisted with aggregate writes.");

    internal static readonly Counter<long> ConcurrencyConflicts = Meter.CreateCounter<long>(
        ConcurrencyConflictCounterName,
        unit: "{conflict}",
        description: "Number of optimistic concurrency or unique constraint conflicts mapped by persistence.");
}

internal static partial class PersistenceLog
{
    [LoggerMessage(
        EventId = 2001,
        Level = LogLevel.Debug,
        Message = "Persisted {OutboxCount} outbox message(s) in schema '{Schema}'.")]
    public static partial void OutboxMessagesPersisted(ILogger logger, int outboxCount, string schema);

    [LoggerMessage(
        EventId = 2002,
        Level = LogLevel.Warning,
        Message = "Concurrency conflict detected in schema '{Schema}'.")]
    public static partial void ConcurrencyConflict(ILogger logger, Exception exception, string schema);

    [LoggerMessage(
        EventId = 2003,
        Level = LogLevel.Information,
        Message = "Provisioned PostgreSQL schema '{Schema}' and least-privilege role '{RoleName}'.")]
    public static partial void ModuleRoleProvisioned(ILogger logger, string schema, string roleName);
}
