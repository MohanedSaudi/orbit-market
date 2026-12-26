using System.Data;
using System.Diagnostics;
using System.Globalization;

using Dapper;

using Microsoft.Extensions.Logging;

using Npgsql;

namespace Orbit.BuildingBlocks.Infrastructure.Persistence.Partitioning;

/// <summary>Options controlling expand-contract monthly partitioning and chunked backfill.</summary>
public sealed record PartitionExpandOptions(
    int MonthsAhead = 3,
    int BackfillBatchSize = 1_000,
    TimeSpan? LockTimeout = null)
{
    public static readonly TimeSpan DefaultLockTimeout = TimeSpan.FromSeconds(2);

    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(MonthsAhead, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MonthsAhead, 24);
        ArgumentOutOfRangeException.ThrowIfLessThan(BackfillBatchSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(BackfillBatchSize, 100_000);

        if (LockTimeout.HasValue && LockTimeout.Value <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(LockTimeout), "LockTimeout must be greater than zero.");
        }
    }
}

/// <summary>Outcome of the expand + dual-write + backfill phase.</summary>
public sealed record PartitionExpandResult(
    bool AlreadyPartitioned,
    int PartitionsCreated,
    long RowsBackfilled,
    int BackfillBatches);

/// <summary>Outcome of the atomic rename cutover phase.</summary>
public sealed record PartitionCutoverResult(
    bool AlreadyPartitioned,
    string LegacyTableName,
    long VerifiedRowCount);

/// <summary>
/// Executes zero-downtime expand-contract PostgreSQL 18 monthly range partitioning and idempotent
/// monthly partition provisioning.
/// </summary>
public sealed class MonthlyPartitionMigrator(
    TimeProvider timeProvider,
    ILogger<MonthlyPartitionMigrator> logger)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly ILogger<MonthlyPartitionMigrator> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    /// <summary>
    /// Idempotently creates monthly child partitions covering <paramref name="fromUtc"/> through
    /// <paramref name="toUtcInclusive"/> if the target table is declaratively partitioned (<c>relkind = 'p'</c>).
    /// </summary>
    public async Task<int> EnsurePartitionsAsync(
        NpgsqlConnection connection,
        PartitionedTableSpec spec,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtcInclusive,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(spec);

        string? relkind = await GetRelKindAsync(connection, spec.Schema, spec.TableName, null, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(relkind, "p", StringComparison.Ordinal))
        {
            PartitioningLog.TableSkippedNotPartitioned(_logger, spec.QualifiedName);
            return 0;
        }

        IReadOnlyList<PartitionMonthRange> months = PartitionMonthRange.EnumerateMonths(fromUtc, toUtcInclusive);
        return await EnsurePartitionsForParentAsync(
            connection,
            spec,
            spec.TableName,
            months,
            createDefault: false,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Phase 1 &amp; 2 (Expand + Backfill): creates the shadow partitioned table, clones compatible indexes,
    /// provisions monthly partitions, installs the dual-write sync trigger, and backfills existing rows
    /// in bounded <c>FOR SHARE</c> keyset batches without blocking live reads or inserts.
    /// </summary>
    public async Task<PartitionExpandResult> ExpandAndBackfillAsync(
        NpgsqlConnection connection,
        PartitionedTableSpec spec,
        PartitionExpandOptions? options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(spec);

        PartitionExpandOptions effective = options ?? new PartitionExpandOptions();
        effective.Validate();

        using Activity? activity = PersistenceTelemetry.ActivitySource.StartActivity("persistence.partition.expand");
        activity?.SetTag("orbit.db.table", spec.QualifiedName);

        string? relkind = await GetRelKindAsync(connection, spec.Schema, spec.TableName, null, cancellationToken).ConfigureAwait(false);
        if (string.Equals(relkind, "p", StringComparison.Ordinal))
        {
            return new PartitionExpandResult(AlreadyPartitioned: true, PartitionsCreated: 0, RowsBackfilled: 0, BackfillBatches: 0);
        }

        if (!string.Equals(relkind, "r", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Table '{spec.QualifiedName}' does not exist as a regular table.");
        }

        await EnsureInboundForeignKeysCompatibleAsync(connection, spec, null, cancellationToken).ConfigureAwait(false);
        string[] columns = await GetLiveDataColumnsAsync(connection, spec, cancellationToken).ConfigureAwait(false);

        await connection.ExecuteAsync(new CommandDefinition(BuildShadowTableSql(spec), cancellationToken: cancellationToken))
            .ConfigureAwait(false);
        await CloneCompatibleIndexesAsync(connection, spec, cancellationToken).ConfigureAwait(false);

        (DateTimeOffset? minKey, DateTimeOffset? maxKey) = await GetKeyBoundsAsync(connection, spec, cancellationToken).ConfigureAwait(false);
        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        DateTimeOffset rangeStart = minKey.HasValue && minKey.Value < nowUtc ? minKey.Value : nowUtc;
        DateTimeOffset lookaheadEnd = nowUtc.AddMonths(effective.MonthsAhead);
        DateTimeOffset rangeEnd = maxKey.HasValue && maxKey.Value > lookaheadEnd ? maxKey.Value : lookaheadEnd;

        IReadOnlyList<PartitionMonthRange> months = PartitionMonthRange.EnumerateMonths(rangeStart, rangeEnd);
        int created = await EnsurePartitionsForParentAsync(
            connection,
            spec,
            spec.ShadowTableName,
            months,
            spec.CreateDefaultPartition,
            cancellationToken).ConfigureAwait(false);

        await connection.ExecuteAsync(new CommandDefinition(BuildDualWriteTriggerSql(spec, columns), cancellationToken: cancellationToken))
            .ConfigureAwait(false);
        (long rowsBackfilled, int batches) = await BackfillInBatchesAsync(
            connection,
            spec,
            columns,
            effective.BackfillBatchSize,
            cancellationToken).ConfigureAwait(false);

        PartitioningLog.TableExpandedAndBackfilled(_logger, spec.QualifiedName, created, rowsBackfilled, batches);
        return new PartitionExpandResult(AlreadyPartitioned: false, created, rowsBackfilled, batches);
    }

    /// <summary>
    /// Phase 3 (Cutover): acquires a short <c>lock_timeout</c>-bounded lock, performs final delta sync
    /// and row-count verification, drops the sync trigger, and atomically swaps the shadow partitioned table live.
    /// </summary>
    public async Task<PartitionCutoverResult> CutoverAsync(
        NpgsqlConnection connection,
        PartitionedTableSpec spec,
        TimeSpan? lockTimeout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(spec);

        TimeSpan effectiveTimeout = lockTimeout ?? PartitionExpandOptions.DefaultLockTimeout;
        if (effectiveTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(lockTimeout), "LockTimeout must be greater than zero.");
        }

        using Activity? activity = PersistenceTelemetry.ActivitySource.StartActivity("persistence.partition.cutover");
        activity?.SetTag("orbit.db.table", spec.QualifiedName);

        string? relkind = await GetRelKindAsync(connection, spec.Schema, spec.TableName, null, cancellationToken).ConfigureAwait(false);
        if (string.Equals(relkind, "p", StringComparison.Ordinal))
        {
            return new PartitionCutoverResult(AlreadyPartitioned: true, spec.LegacyTableName, VerifiedRowCount: 0);
        }

        string[] columns = await GetLiveDataColumnsAsync(connection, spec, cancellationToken).ConfigureAwait(false);
        string colsSql = string.Join(", ", columns.Select(Quote));

        await using NpgsqlTransaction tx = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        int timeoutMs = Math.Max(1, (int)Math.Ceiling(effectiveTimeout.TotalMilliseconds));
        await connection.ExecuteAsync(new CommandDefinition(
            "SELECT set_config('lock_timeout', @TimeoutMs, true);",
            new { TimeoutMs = $"{timeoutMs}ms" },
            transaction: tx,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        await connection.ExecuteAsync(new CommandDefinition(
            $"""LOCK TABLE {Quote(spec.Schema)}.{Quote(spec.TableName)} IN ACCESS EXCLUSIVE MODE;""",
            transaction: tx,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        InboundForeignKeyRow[] inboundFks = await EnsureInboundForeignKeysCompatibleAsync(
            connection,
            spec,
            tx,
            cancellationToken).ConfigureAwait(false);

        await connection.ExecuteAsync(new CommandDefinition(
            $"""
            INSERT INTO {Quote(spec.Schema)}.{Quote(spec.ShadowTableName)} ({colsSql})
            SELECT {colsSql} FROM {Quote(spec.Schema)}.{Quote(spec.TableName)}
            ON CONFLICT ({Quote(spec.PartitionKeyColumn)}, {Quote(spec.PrimaryKeyColumn)}) DO NOTHING;
            """,
            transaction: tx,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        ParityRow parity = await connection.QuerySingleAsync<ParityRow>(new CommandDefinition(
            $"""
            SELECT
                (SELECT count(*) FROM {Quote(spec.Schema)}.{Quote(spec.TableName)}) AS LiveCount,
                (SELECT count(*) FROM {Quote(spec.Schema)}.{Quote(spec.ShadowTableName)}) AS ShadowCount;
            """,
            transaction: tx,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        if (parity.LiveCount != parity.ShadowCount)
        {
            throw new InvalidOperationException(
                $"Partition cutover aborted for '{spec.QualifiedName}': row count mismatch (live={parity.LiveCount}, shadow={parity.ShadowCount}).");
        }

        foreach (InboundForeignKeyRow fk in inboundFks)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                $"""ALTER TABLE {Quote(fk.SourceSchema)}.{Quote(fk.SourceTable)} DROP CONSTRAINT {Quote(fk.ConstraintName)};""",
                transaction: tx,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
        }

        await connection.ExecuteAsync(new CommandDefinition(
            $"""
            DROP TRIGGER IF EXISTS {Quote(spec.SyncTriggerName)} ON {Quote(spec.Schema)}.{Quote(spec.TableName)};
            ALTER TABLE {Quote(spec.Schema)}.{Quote(spec.TableName)} RENAME TO {Quote(spec.LegacyTableName)};
            ALTER TABLE {Quote(spec.Schema)}.{Quote(spec.ShadowTableName)} RENAME TO {Quote(spec.TableName)};
            """,
            transaction: tx,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        foreach (InboundForeignKeyRow fk in inboundFks)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                $"""ALTER TABLE {Quote(fk.SourceSchema)}.{Quote(fk.SourceTable)} ADD CONSTRAINT {Quote(fk.ConstraintName)} {fk.ConstraintDef};""",
                transaction: tx,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        PartitioningTelemetry.CutoversCompleted.Add(1, new KeyValuePair<string, object?>("orbit.db.table", spec.QualifiedName));
        PartitioningLog.TableCutoverCompleted(_logger, spec.QualifiedName, spec.LegacyTableName, parity.LiveCount);
        return new PartitionCutoverResult(AlreadyPartitioned: false, spec.LegacyTableName, parity.LiveCount);
    }

    /// <summary>Phase 4 (Contract): idempotently drops the legacy pre-cutover table and dual-write sync function.</summary>
    public async Task<bool> ContractAsync(
        NpgsqlConnection connection,
        PartitionedTableSpec spec,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(spec);

        string? legacyRelkind = await GetRelKindAsync(connection, spec.Schema, spec.LegacyTableName, null, cancellationToken).ConfigureAwait(false);

        await connection.ExecuteAsync(new CommandDefinition(
            $"""
            DROP TABLE IF EXISTS {Quote(spec.Schema)}.{Quote(spec.LegacyTableName)};
            DROP FUNCTION IF EXISTS {Quote(spec.Schema)}.{Quote(spec.SyncFunctionName)}();
            """,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        if (!string.IsNullOrEmpty(legacyRelkind))
        {
            PartitioningLog.LegacyTableContracted(_logger, spec.QualifiedName, spec.LegacyTableName);
            return true;
        }

        return false;
    }

    internal static string BuildShadowTableSql(PartitionedTableSpec spec) =>
        $"""
        CREATE TABLE IF NOT EXISTS {Quote(spec.Schema)}.{Quote(spec.ShadowTableName)} (
            LIKE {Quote(spec.Schema)}.{Quote(spec.TableName)}
            INCLUDING DEFAULTS INCLUDING CONSTRAINTS INCLUDING GENERATED INCLUDING STORAGE INCLUDING COMPRESSION,
            PRIMARY KEY ({Quote(spec.PartitionKeyColumn)}, {Quote(spec.PrimaryKeyColumn)})
        ) PARTITION BY RANGE ({Quote(spec.PartitionKeyColumn)});
        """;

    internal static string BuildMonthlyPartitionSql(PartitionedTableSpec spec, string parentTableName, PartitionMonthRange range)
    {
        string partitionName = spec.FormatPartitionName(range.Year, range.Month);
        string fromLiteral = range.StartUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        string toLiteral = range.EndUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

        return $"""
            CREATE TABLE IF NOT EXISTS {Quote(spec.Schema)}.{Quote(partitionName)}
            PARTITION OF {Quote(spec.Schema)}.{Quote(parentTableName)}
            FOR VALUES FROM ('{fromLiteral}') TO ('{toLiteral}');
            """;
    }

    internal static string? BuildCloneIndexSql(
        PartitionedTableSpec spec,
        string indexName,
        bool isUnique,
        bool includesPartitionKey,
        string indexDef)
    {
        if (isUnique && !includesPartitionKey)
        {
            return null;
        }

        int usingPos = indexDef.IndexOf(" USING ", StringComparison.Ordinal);
        if (usingPos < 0)
        {
            return null;
        }

        string baseName = indexName.Length > 58 ? indexName[..58] : indexName;
        string shadowIndexName = $"{baseName}_part";
        string prefix = isUnique ? "CREATE UNIQUE INDEX IF NOT EXISTS" : "CREATE INDEX IF NOT EXISTS";
        return $"{prefix} {Quote(shadowIndexName)} ON {Quote(spec.Schema)}.{Quote(spec.ShadowTableName)}{indexDef[usingPos..]};";
    }

    internal static string BuildDualWriteTriggerSql(PartitionedTableSpec spec, IReadOnlyList<string> columns)
    {
        string colsSql = string.Join(", ", columns.Select(Quote));
        string newValsSql = string.Join(", ", columns.Select(c => $"NEW.{Quote(c)}"));
        string pk = Quote(spec.PrimaryKeyColumn);
        string part = Quote(spec.PartitionKeyColumn);

        return $"""
            CREATE OR REPLACE FUNCTION {Quote(spec.Schema)}.{Quote(spec.SyncFunctionName)}()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $$
            BEGIN
                IF TG_OP = 'DELETE' THEN
                    DELETE FROM {Quote(spec.Schema)}.{Quote(spec.ShadowTableName)}
                    WHERE {part} = OLD.{part} AND {pk} = OLD.{pk};
                    RETURN OLD;
                ELSIF TG_OP = 'UPDATE' THEN
                    DELETE FROM {Quote(spec.Schema)}.{Quote(spec.ShadowTableName)}
                    WHERE ({part} = OLD.{part} AND {pk} = OLD.{pk})
                       OR ({part} = NEW.{part} AND {pk} = NEW.{pk});
                    INSERT INTO {Quote(spec.Schema)}.{Quote(spec.ShadowTableName)} ({colsSql})
                    VALUES ({newValsSql})
                    ON CONFLICT ({part}, {pk}) DO NOTHING;
                    RETURN NEW;
                ELSIF TG_OP = 'INSERT' THEN
                    INSERT INTO {Quote(spec.Schema)}.{Quote(spec.ShadowTableName)} ({colsSql})
                    VALUES ({newValsSql})
                    ON CONFLICT ({part}, {pk}) DO NOTHING;
                    RETURN NEW;
                END IF;
                RETURN NULL;
            END;
            $$;

            DROP TRIGGER IF EXISTS {Quote(spec.SyncTriggerName)} ON {Quote(spec.Schema)}.{Quote(spec.TableName)};
            CREATE TRIGGER {Quote(spec.SyncTriggerName)}
            AFTER INSERT OR UPDATE OR DELETE ON {Quote(spec.Schema)}.{Quote(spec.TableName)}
            FOR EACH ROW EXECUTE FUNCTION {Quote(spec.Schema)}.{Quote(spec.SyncFunctionName)}();
            """;
    }

    private async Task<int> EnsurePartitionsForParentAsync(
        NpgsqlConnection connection,
        PartitionedTableSpec spec,
        string parentTableName,
        IReadOnlyList<PartitionMonthRange> months,
        bool createDefault,
        CancellationToken cancellationToken)
    {
        using Activity? activity = PersistenceTelemetry.ActivitySource.StartActivity("persistence.partition.ensure");
        activity?.SetTag("orbit.db.table", spec.QualifiedName);

        await using NpgsqlTransaction tx = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        await connection.ExecuteAsync(new CommandDefinition(
            "SELECT pg_advisory_xact_lock(hashtext(@LockKey));",
            new { LockKey = $"orbit:partition:{spec.Schema}.{parentTableName}" },
            transaction: tx,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        HashSet<string> existing = [.. await connection.QueryAsync<string>(new CommandDefinition(
            """
            SELECT child.relname
            FROM pg_inherits i
            JOIN pg_class parent ON parent.oid = i.inhparent
            JOIN pg_namespace pn ON pn.oid = parent.relnamespace
            JOIN pg_class child ON child.oid = i.inhrelid
            WHERE pn.nspname = @Schema AND parent.relname = @Parent;
            """,
            new { spec.Schema, Parent = parentTableName },
            transaction: tx,
            cancellationToken: cancellationToken)).ConfigureAwait(false)];

        int created = 0;
        foreach (PartitionMonthRange range in months)
        {
            string partitionName = spec.FormatPartitionName(range.Year, range.Month);
            if (existing.Contains(partitionName))
            {
                continue;
            }

            await connection.ExecuteAsync(new CommandDefinition(
                BuildMonthlyPartitionSql(spec, parentTableName, range),
                transaction: tx,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
            created++;
        }

        if (createDefault && !existing.Contains(spec.DefaultPartitionName))
        {
            await connection.ExecuteAsync(new CommandDefinition(
                $"""
                CREATE TABLE IF NOT EXISTS {Quote(spec.Schema)}.{Quote(spec.DefaultPartitionName)}
                PARTITION OF {Quote(spec.Schema)}.{Quote(parentTableName)}
                DEFAULT;
                """,
                transaction: tx,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        if (created > 0)
        {
            PartitioningTelemetry.PartitionsCreated.Add(created, new KeyValuePair<string, object?>("orbit.db.table", spec.QualifiedName));
            PartitioningLog.PartitionsCreated(_logger, created, spec.QualifiedName);
        }

        return created;
    }

    /// <summary>
    /// Returns <see langword="true"/> when an inbound foreign key references the exact composite
    /// (<c>partition_key</c>, <c>primary_key</c>) pair required for declarative range partitioning.
    /// </summary>
    public static bool IsPartitionCompatibleForeignKey(
        IReadOnlyCollection<string> referencedColumns,
        PartitionedTableSpec spec)
    {
        ArgumentNullException.ThrowIfNull(referencedColumns);
        ArgumentNullException.ThrowIfNull(spec);

        return referencedColumns.Count == 2
            && referencedColumns.Contains(spec.PartitionKeyColumn, StringComparer.Ordinal)
            && referencedColumns.Contains(spec.PrimaryKeyColumn, StringComparer.Ordinal);
    }

    private static async Task<InboundForeignKeyRow[]> EnsureInboundForeignKeysCompatibleAsync(
        NpgsqlConnection connection,
        PartitionedTableSpec spec,
        NpgsqlTransaction? transaction,
        CancellationToken cancellationToken)
    {
        InboundForeignKeyRow[] inboundFks = [.. await connection.QueryAsync<InboundForeignKeyRow>(new CommandDefinition(
            """
            SELECT src_ns.nspname AS SourceSchema,
                   src.relname AS SourceTable,
                   con.conname AS ConstraintName,
                   pg_get_constraintdef(con.oid) AS ConstraintDef,
                   ARRAY(
                       SELECT a.attname::text
                       FROM unnest(con.confkey) WITH ORDINALITY AS k(attnum, ord)
                       JOIN pg_attribute a ON a.attrelid = target.oid AND a.attnum = k.attnum
                       ORDER BY k.ord
                   ) AS ReferencedColumns
            FROM pg_constraint con
            JOIN pg_class target ON target.oid = con.confrelid
            JOIN pg_namespace target_ns ON target_ns.oid = target.relnamespace
            JOIN pg_class src ON src.oid = con.conrelid
            JOIN pg_namespace src_ns ON src_ns.oid = src.relnamespace
            WHERE con.contype = 'f'
              AND con.conparentid = 0
              AND target_ns.nspname = @Schema
              AND target.relname = @Table
            ORDER BY src_ns.nspname, src.relname, con.conname;
            """,
            new { spec.Schema, Table = spec.TableName },
            transaction: transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false)];

        string[] blocking =
        [
            .. inboundFks
                .Where(fk => !IsPartitionCompatibleForeignKey(fk.ReferencedColumns, spec))
                .Select(static fk => $"{fk.SourceSchema}.{fk.SourceTable}.{fk.ConstraintName}"),
        ];

        if (blocking.Length > 0)
        {
            throw new InvalidOperationException(
                $"Cannot expand '{spec.QualifiedName}' into a partitioned table while inbound foreign keys exist " +
                $"({string.Join(", ", blocking)}). Migrate child FKs to include '{spec.PartitionKeyColumn}' first.");
        }

        return inboundFks;
    }

    private static async Task<string[]> GetLiveDataColumnsAsync(
        NpgsqlConnection connection,
        PartitionedTableSpec spec,
        CancellationToken cancellationToken)
    {
        ColumnMetadataRow[] columns = [.. await connection.QueryAsync<ColumnMetadataRow>(new CommandDefinition(
            """
            SELECT a.attname AS Name,
                   a.attnotnull AS IsNotNull,
                   pg_catalog.format_type(a.atttypid, a.atttypmod) AS DataType
            FROM pg_attribute a
            JOIN pg_class c ON c.oid = a.attrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = @Schema
              AND c.relname = @Table
              AND a.attnum > 0
              AND NOT a.attisdropped
              AND a.attgenerated = ''
            ORDER BY a.attnum;
            """,
            new { spec.Schema, Table = spec.TableName },
            cancellationToken: cancellationToken)).ConfigureAwait(false)];

        ColumnMetadataRow? partCol = columns.FirstOrDefault(c => string.Equals(c.Name, spec.PartitionKeyColumn, StringComparison.Ordinal));
        if (partCol is null || !partCol.IsNotNull || !partCol.DataType.StartsWith("timestamp with time zone", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Partition key '{spec.QualifiedName}.{spec.PartitionKeyColumn}' must exist as NOT NULL timestamptz.");
        }

        ColumnMetadataRow? pkCol = columns.FirstOrDefault(c => string.Equals(c.Name, spec.PrimaryKeyColumn, StringComparison.Ordinal));
        if (pkCol is null || !pkCol.IsNotNull)
        {
            throw new InvalidOperationException(
                $"Primary key '{spec.QualifiedName}.{spec.PrimaryKeyColumn}' must exist as NOT NULL.");
        }

        return [.. columns.Select(static c => c.Name)];
    }

    private static async Task CloneCompatibleIndexesAsync(
        NpgsqlConnection connection,
        PartitionedTableSpec spec,
        CancellationToken cancellationToken)
    {
        IndexMetadataRow[] indexes = [.. await connection.QueryAsync<IndexMetadataRow>(new CommandDefinition(
            """
            SELECT ic.relname AS IndexName,
                   i.indisunique AS IsUnique,
                   pg_get_indexdef(i.indexrelid) AS IndexDef,
                   EXISTS (
                       SELECT 1
                       FROM unnest(i.indkey) AS k(attnum)
                       JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = k.attnum
                       WHERE a.attname = @PartitionKeyColumn
                   ) AS IncludesPartitionKey
            FROM pg_index i
            JOIN pg_class t ON t.oid = i.indrelid
            JOIN pg_namespace n ON n.oid = t.relnamespace
            JOIN pg_class ic ON ic.oid = i.indexrelid
            WHERE n.nspname = @Schema AND t.relname = @Table AND NOT i.indisprimary;
            """,
            new { spec.Schema, Table = spec.TableName, spec.PartitionKeyColumn },
            cancellationToken: cancellationToken)).ConfigureAwait(false)];

        foreach (IndexMetadataRow idx in indexes)
        {
            string? ddl = BuildCloneIndexSql(spec, idx.IndexName, idx.IsUnique, idx.IncludesPartitionKey, idx.IndexDef);
            if (ddl is not null)
            {
                await connection.ExecuteAsync(new CommandDefinition(ddl, cancellationToken: cancellationToken)).ConfigureAwait(false);
            }
        }
    }

    private static async Task<(DateTimeOffset? MinKey, DateTimeOffset? MaxKey)> GetKeyBoundsAsync(
        NpgsqlConnection connection,
        PartitionedTableSpec spec,
        CancellationToken cancellationToken)
    {
        KeyBoundsRow row = await connection.QuerySingleAsync<KeyBoundsRow>(new CommandDefinition(
            $"""
            SELECT min({Quote(spec.PartitionKeyColumn)}) AS MinKey,
                   max({Quote(spec.PartitionKeyColumn)}) AS MaxKey
            FROM {Quote(spec.Schema)}.{Quote(spec.TableName)};
            """,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return (ToUtcOffset(row.MinKey), ToUtcOffset(row.MaxKey));
    }

    private static async Task<(long RowsBackfilled, int Batches)> BackfillInBatchesAsync(
        NpgsqlConnection connection,
        PartitionedTableSpec spec,
        string[] columns,
        int batchSize,
        CancellationToken cancellationToken)
    {
        string colsSql = string.Join(", ", columns.Select(Quote));
        string part = Quote(spec.PartitionKeyColumn);
        string pk = Quote(spec.PrimaryKeyColumn);

        long totalInserted = 0;
        int batches = 0;
        DateTimeOffset? lastKey = null;
        object? lastId = null;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string whereSql = lastKey.HasValue ? $"WHERE ({part}, {pk}) > (@LastKey, @LastId)" : string.Empty;
            string batchSql = $"""
                WITH batch AS (
                    SELECT {colsSql}
                    FROM {Quote(spec.Schema)}.{Quote(spec.TableName)}
                    {whereSql}
                    ORDER BY {part}, {pk}
                    LIMIT @BatchSize
                    FOR SHARE
                ),
                inserted AS (
                    INSERT INTO {Quote(spec.Schema)}.{Quote(spec.ShadowTableName)} ({colsSql})
                    SELECT {colsSql} FROM batch
                    ON CONFLICT ({part}, {pk}) DO NOTHING
                    RETURNING 1
                )
                SELECT
                    (SELECT count(*) FROM batch) AS FetchedCount,
                    (SELECT count(*) FROM inserted) AS InsertedCount,
                    (SELECT {part} FROM batch ORDER BY {part} DESC, {pk} DESC LIMIT 1) AS LastKey,
                    (SELECT {pk} FROM batch ORDER BY {part} DESC, {pk} DESC LIMIT 1) AS LastId;
                """;

            await using NpgsqlTransaction tx = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
            BackfillBatchRow outcome = await connection.QuerySingleAsync<BackfillBatchRow>(new CommandDefinition(
                batchSql,
                new { LastKey = lastKey, LastId = lastId, BatchSize = batchSize },
                transaction: tx,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

            if (outcome.FetchedCount == 0)
            {
                break;
            }

            batches++;
            totalInserted += outcome.InsertedCount;
            lastKey = ToUtcOffset(outcome.LastKey);
            lastId = outcome.LastId;

            if (outcome.FetchedCount < batchSize)
            {
                break;
            }
        }

        return (totalInserted, batches);
    }

    private static Task<string?> GetRelKindAsync(
        NpgsqlConnection connection,
        string schema,
        string table,
        NpgsqlTransaction? transaction,
        CancellationToken cancellationToken) =>
        connection.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            """
            SELECT c.relkind::text
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = @Schema AND c.relname = @Table;
            """,
            new { Schema = schema, Table = table },
            transaction: transaction,
            cancellationToken: cancellationToken));

    private static DateTimeOffset? ToUtcOffset(DateTime? value) =>
        value.HasValue ? new DateTimeOffset(DateTime.SpecifyKind(value.Value, DateTimeKind.Utc), TimeSpan.Zero) : null;

    private static string Quote(string identifier) => $"\"{identifier}\"";

    private sealed class ColumnMetadataRow
    {
        public string Name { get; init; } = string.Empty;

        public bool IsNotNull { get; init; }

        public string DataType { get; init; } = string.Empty;
    }

    private sealed class IndexMetadataRow
    {
        public string IndexName { get; init; } = string.Empty;

        public bool IsUnique { get; init; }

        public string IndexDef { get; init; } = string.Empty;

        public bool IncludesPartitionKey { get; init; }
    }

    private sealed class KeyBoundsRow
    {
        public DateTime? MinKey { get; init; }

        public DateTime? MaxKey { get; init; }
    }

    private sealed class ParityRow
    {
        public long LiveCount { get; init; }

        public long ShadowCount { get; init; }
    }

    private sealed class InboundForeignKeyRow
    {
        public string SourceSchema { get; init; } = string.Empty;

        public string SourceTable { get; init; } = string.Empty;

        public string ConstraintName { get; init; } = string.Empty;

        public string ConstraintDef { get; init; } = string.Empty;

        public string[] ReferencedColumns { get; init; } = [];
    }

    private sealed class BackfillBatchRow
    {
        public long FetchedCount { get; init; }

        public long InsertedCount { get; init; }

        public DateTime? LastKey { get; init; }

        public object? LastId { get; init; }
    }
}
