using System.Data.Common;
using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Npgsql;

namespace Orbit.BuildingBlocks.Infrastructure.Persistence.Partitioning;

/// <summary>Configuration for <see cref="PartitionPreCreationJob"/>.</summary>
public sealed class PartitionPreCreationOptions
{
    public const string DefaultJobId = "persistence-partition-precreate";

    public const string DefaultCronExpression = "0 2 * * *";

    /// <summary>Number of future calendar months to keep pre-created ahead of the current UTC month (default 3).</summary>
    public int MonthsAhead { get; init; } = 3;

    /// <summary>Recurring UTC cron expression for partition pre-creation (default daily at 02:00 UTC).</summary>
    public string CronExpression { get; init; } = DefaultCronExpression;

    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(MonthsAhead, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MonthsAhead, 24);

        if (string.IsNullOrWhiteSpace(CronExpression))
        {
            throw new ArgumentException("CronExpression must be provided.", nameof(CronExpression));
        }
    }
}

/// <summary>Outcome summary of one <see cref="PartitionPreCreationJob"/> run.</summary>
public sealed record PartitionPreCreationResult(
    int TablesChecked,
    int PartitionsCreated,
    IReadOnlyDictionary<string, int> CreatedByTable);

/// <summary>
/// Hangfire-schedulable recurring maintenance job that pre-creates monthly PostgreSQL range partitions
/// <see cref="PartitionPreCreationOptions.MonthsAhead"/> months ahead (default 3) across all registered tables.
/// </summary>
public sealed class PartitionPreCreationJob
{
    public const string JobId = PartitionPreCreationOptions.DefaultJobId;

    public const string DefaultCronExpression = PartitionPreCreationOptions.DefaultCronExpression;

    private readonly IDbConnectionFactory _connectionFactory;
    private readonly IReadOnlyList<PartitionedTableSpec> _tables;
    private readonly MonthlyPartitionMigrator _migrator;
    private readonly PartitionPreCreationOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PartitionPreCreationJob> _logger;

    public PartitionPreCreationJob(
        IDbConnectionFactory connectionFactory,
        IEnumerable<PartitionedTableSpec> tables,
        MonthlyPartitionMigrator migrator,
        PartitionPreCreationOptions options,
        TimeProvider timeProvider,
        ILogger<PartitionPreCreationJob> logger)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentNullException.ThrowIfNull(migrator);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        options.Validate();

        _connectionFactory = connectionFactory;
        _tables = [.. tables];
        _migrator = migrator;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<PartitionPreCreationResult> ExecuteAsync(CancellationToken cancellationToken)
    {
        using Activity? activity = PersistenceTelemetry.ActivitySource.StartActivity("persistence.partition.precreate_job");
        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        DateTimeOffset targetEndUtc = nowUtc.AddMonths(_options.MonthsAhead);

        var createdByTable = new Dictionary<string, int>(StringComparer.Ordinal);
        int totalCreated = 0;

        await using DbConnection dbConnection = await _connectionFactory
            .OpenWriteConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        if (dbConnection is not NpgsqlConnection npgsqlConnection)
        {
            throw new InvalidOperationException("PartitionPreCreationJob requires an NpgsqlConnection.");
        }

        foreach (PartitionedTableSpec table in _tables)
        {
            cancellationToken.ThrowIfCancellationRequested();

            int created = await _migrator
                .EnsurePartitionsAsync(npgsqlConnection, table, nowUtc, targetEndUtc, cancellationToken)
                .ConfigureAwait(false);

            createdByTable[table.QualifiedName] = created;
            totalCreated += created;
        }

        activity?.SetTag("orbit.persistence.partitions.tables_checked", _tables.Count);
        activity?.SetTag("orbit.persistence.partitions.created", totalCreated);
        PartitioningLog.PreCreationJobCompleted(_logger, _tables.Count, totalCreated, _options.MonthsAhead);

        return new PartitionPreCreationResult(_tables.Count, totalCreated, createdByTable);
    }
}
