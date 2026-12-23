using System.Diagnostics.Metrics;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Orbit.BuildingBlocks.Infrastructure.Persistence.Partitioning;

/// <summary>OpenTelemetry metrics for PostgreSQL monthly table partitioning.</summary>
public static class PartitioningTelemetry
{
    public const string PartitionsCreatedCounterName = "orbit.persistence.partitions.created";

    public const string CutoversCompletedCounterName = "orbit.persistence.partitions.cutovers";

    private static readonly Meter Meter = new(PersistenceTelemetry.MeterName);

    internal static readonly Counter<long> PartitionsCreated = Meter.CreateCounter<long>(
        PartitionsCreatedCounterName,
        unit: "{partition}",
        description: "Number of PostgreSQL monthly range partitions created.");

    internal static readonly Counter<long> CutoversCompleted = Meter.CreateCounter<long>(
        CutoversCompletedCounterName,
        unit: "{cutover}",
        description: "Number of tables cut over to declarative monthly range partitioning.");
}

internal static partial class PartitioningLog
{
    [LoggerMessage(
        EventId = 2101,
        Level = LogLevel.Information,
        Message = "Created {PartitionCount} monthly partition(s) for '{TableName}'.")]
    public static partial void PartitionsCreated(ILogger logger, int partitionCount, string tableName);

    [LoggerMessage(
        EventId = 2102,
        Level = LogLevel.Debug,
        Message = "Skipped partition pre-creation for '{TableName}' because it is not declaratively partitioned.")]
    public static partial void TableSkippedNotPartitioned(ILogger logger, string tableName);

    [LoggerMessage(
        EventId = 2103,
        Level = LogLevel.Information,
        Message = "Expanded and backfilled '{TableName}': created {PartitionCount} partition(s), backfilled {RowsBackfilled} row(s) in {BatchCount} batch(es).")]
    public static partial void TableExpandedAndBackfilled(ILogger logger, string tableName, int partitionCount, long rowsBackfilled, int batchCount);

    [LoggerMessage(
        EventId = 2104,
        Level = LogLevel.Information,
        Message = "Completed partition cutover for '{TableName}' (legacy table '{LegacyTableName}', verified {VerifiedRowCount} row(s)).")]
    public static partial void TableCutoverCompleted(ILogger logger, string tableName, string legacyTableName, long verifiedRowCount);

    [LoggerMessage(
        EventId = 2105,
        Level = LogLevel.Information,
        Message = "Contracted legacy table '{LegacyTableName}' for partitioned table '{TableName}'.")]
    public static partial void LegacyTableContracted(ILogger logger, string tableName, string legacyTableName);

    [LoggerMessage(
        EventId = 2106,
        Level = LogLevel.Information,
        Message = "Partition pre-creation job checked {TablesChecked} table(s) and created {PartitionsCreated} partition(s) ({MonthsAhead} months ahead).")]
    public static partial void PreCreationJobCompleted(ILogger logger, int tablesChecked, int partitionsCreated, int monthsAhead);
}

/// <summary>DI registration helpers for Orbit monthly table partitioning services.</summary>
public static class PartitioningServiceCollectionExtensions
{
    public static IServiceCollection AddOrbitPartitioning(
        this IServiceCollection services,
        IEnumerable<PartitionedTableSpec> tables,
        PartitionPreCreationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(tables);

        PartitionPreCreationOptions effectiveOptions = options ?? new PartitionPreCreationOptions();
        effectiveOptions.Validate();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(effectiveOptions);
        services.TryAddSingleton<MonthlyPartitionMigrator>();
        services.TryAddTransient<PartitionPreCreationJob>();

        foreach (PartitionedTableSpec table in tables)
        {
            ArgumentNullException.ThrowIfNull(table);
            services.AddSingleton(table);
        }

        return services;
    }
}
