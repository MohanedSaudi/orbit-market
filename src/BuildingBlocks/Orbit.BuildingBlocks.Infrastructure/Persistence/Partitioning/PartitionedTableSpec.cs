namespace Orbit.BuildingBlocks.Infrastructure.Persistence.Partitioning;

/// <summary>
/// Declarative monthly range-partitioning specification for a PostgreSQL table.
/// </summary>
public sealed record PartitionedTableSpec
{
    public PartitionedTableSpec(
        string schema,
        string tableName,
        string partitionKeyColumn,
        string primaryKeyColumn,
        bool createDefaultPartition = true)
    {
        ModuleRoleProvisioner.ValidateIdentifier(schema, nameof(schema));
        ModuleRoleProvisioner.ValidateIdentifier(tableName, nameof(tableName));
        ModuleRoleProvisioner.ValidateIdentifier(partitionKeyColumn, nameof(partitionKeyColumn));
        ModuleRoleProvisioner.ValidateIdentifier(primaryKeyColumn, nameof(primaryKeyColumn));

        Schema = schema;
        TableName = tableName;
        PartitionKeyColumn = partitionKeyColumn;
        PrimaryKeyColumn = primaryKeyColumn;
        CreateDefaultPartition = createDefaultPartition;

        ModuleRoleProvisioner.ValidateIdentifier(ShadowTableName, nameof(tableName));
        ModuleRoleProvisioner.ValidateIdentifier(LegacyTableName, nameof(tableName));
        ModuleRoleProvisioner.ValidateIdentifier(DefaultPartitionName, nameof(tableName));
        ModuleRoleProvisioner.ValidateIdentifier(SyncTriggerName, nameof(tableName));
        ModuleRoleProvisioner.ValidateIdentifier(SyncFunctionName, nameof(tableName));
        ModuleRoleProvisioner.ValidateIdentifier(FormatPartitionName(2026, 1), nameof(tableName));
    }

    public string Schema { get; }

    public string TableName { get; }

    public string PartitionKeyColumn { get; }

    public string PrimaryKeyColumn { get; }

    public bool CreateDefaultPartition { get; }

    public string QualifiedName => $"{Schema}.{TableName}";

    public string ShadowTableName => $"{TableName}_part";

    public string LegacyTableName => $"{TableName}_legacy";

    public string DefaultPartitionName => $"{TableName}_default";

    public string SyncTriggerName => $"trg_{TableName}_part_sync";

    public string SyncFunctionName => $"fn_{TableName}_part_sync";

    /// <summary>Formats the deterministic monthly child partition name (<c>{table}_yYYYYmMM</c>).</summary>
    public string FormatPartitionName(int year, int month)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(year, 1970);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(year, 9999);
        ArgumentOutOfRangeException.ThrowIfLessThan(month, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(month, 12);

        return $"{TableName}_y{year:0000}m{month:00}";
    }
}

/// <summary>Half-open UTC calendar month range <c>[StartUtc, EndUtc)</c> for PostgreSQL range partitions.</summary>
public sealed record PartitionMonthRange(int Year, int Month)
{
    public DateTimeOffset StartUtc => new(Year, Month, 1, 0, 0, 0, TimeSpan.Zero);

    public DateTimeOffset EndUtc => StartUtc.AddMonths(1);

    /// <summary>Enumerates all UTC calendar months covering <paramref name="fromUtc"/> through <paramref name="toUtcInclusive"/>.</summary>
    public static IReadOnlyList<PartitionMonthRange> EnumerateMonths(
        DateTimeOffset fromUtc,
        DateTimeOffset toUtcInclusive)
    {
        DateTimeOffset start = ToMonthStartUtc(fromUtc);
        DateTimeOffset end = ToMonthStartUtc(toUtcInclusive);
        if (end < start)
        {
            throw new ArgumentOutOfRangeException(nameof(toUtcInclusive), "End timestamp must not precede start timestamp.");
        }

        List<PartitionMonthRange> months = [];
        for (DateTimeOffset cursor = start; cursor <= end; cursor = cursor.AddMonths(1))
        {
            months.Add(new PartitionMonthRange(cursor.Year, cursor.Month));
        }

        return months;
    }

    /// <summary>Enumerates the current UTC month plus <paramref name="monthsAhead"/> future calendar months.</summary>
    public static IReadOnlyList<PartitionMonthRange> ForLookahead(DateTimeOffset utcNow, int monthsAhead)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(monthsAhead);
        DateTimeOffset currentMonth = ToMonthStartUtc(utcNow);
        return EnumerateMonths(currentMonth, currentMonth.AddMonths(monthsAhead));
    }

    private static DateTimeOffset ToMonthStartUtc(DateTimeOffset value)
    {
        DateTimeOffset utc = value.ToUniversalTime();
        return new DateTimeOffset(utc.Year, utc.Month, 1, 0, 0, 0, TimeSpan.Zero);
    }
}

/// <summary>Canonical Orbit platform table specifications eligible for monthly range partitioning (ADR-0018).</summary>
public static class OrbitPartitionedTables
{
    public static readonly PartitionedTableSpec SubOrders = new("ordering", "sub_orders", "placed_at", "id");

    public static readonly PartitionedTableSpec JournalEntries = new("payments", "journal_entries", "posted_at", "id");

    public static PartitionedTableSpec Outbox(string schema) =>
        new(schema, "outbox_messages", "occurred_at", "event_id");
}
