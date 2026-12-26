using Dapper;

using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.BuildingBlocks.Infrastructure.Persistence.Partitioning;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Persistence.Partitioning;

[Collection(PostgresTestSuite.Name)]
[Trait("Category", "Integration")]
public sealed class MonthlyPartitionMigratorTests(PostgresFixture postgres)
{
    [Fact]
    public async Task ExpandBackfillCutoverContract_MigratesLiveTableWithExistingDataAndLiveMutationsWithoutDowntime()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string schema = $"part_live_{Guid.NewGuid():N}"[..18];
        await CreateLiveOutboxTableAsync(schema, ct);

        var now = new DateTimeOffset(2026, 11, 15, 10, 0, 0, TimeSpan.Zero);
        var clock = new TestTimeProvider(now);
        var migrator = new MonthlyPartitionMigrator(clock, NullLogger<MonthlyPartitionMigrator>.Instance);
        PartitionedTableSpec spec = OrbitPartitionedTables.Outbox(schema);

        // Seed existing data across 3 historical months (Sep, Oct, Nov 2026).
        Guid sepId = await InsertOutboxRowAsync(schema, new DateTimeOffset(2026, 9, 10, 8, 0, 0, TimeSpan.Zero), "seed-sep", ct);
        Guid octUpdateId = await InsertOutboxRowAsync(schema, new DateTimeOffset(2026, 10, 5, 12, 0, 0, TimeSpan.Zero), "seed-oct-v1", ct);
        Guid octDeleteId = await InsertOutboxRowAsync(schema, new DateTimeOffset(2026, 10, 20, 12, 0, 0, TimeSpan.Zero), "seed-oct-del", ct);
        Guid novId = await InsertOutboxRowAsync(schema, new DateTimeOffset(2026, 11, 2, 9, 0, 0, TimeSpan.Zero), "seed-nov", ct);

        await using NpgsqlConnection conn = await postgres.OpenAdminConnectionAsync(ct);

        PartitionExpandResult expand = await migrator.ExpandAndBackfillAsync(
            conn,
            spec,
            new PartitionExpandOptions(MonthsAhead: 3, BackfillBatchSize: 2),
            ct);

        Assert.False(expand.AlreadyPartitioned);
        Assert.Equal(4, expand.RowsBackfilled);
        Assert.True(expand.BackfillBatches >= 2);
        Assert.True(expand.PartitionsCreated >= 6); // Sep 2026 .. Feb 2027

        // Simulate concurrent live writes after expand/backfill while dual-write trigger is active.
        Guid liveInsertId = await InsertOutboxRowAsync(schema, new DateTimeOffset(2026, 11, 15, 11, 0, 0, TimeSpan.Zero), "live-insert", ct);
        await conn.ExecuteAsync(new CommandDefinition(
            $"""UPDATE "{schema}".outbox_messages SET aggregate_id = 'seed-oct-v2', processed_at = @Now WHERE event_id = @Id;""",
            new { Now = now, Id = octUpdateId },
            cancellationToken: ct));
        await conn.ExecuteAsync(new CommandDefinition(
            $"""DELETE FROM "{schema}".outbox_messages WHERE event_id = @Id;""",
            new { Id = octDeleteId },
            cancellationToken: ct));

        // Atomic cutover to partitioned table.
        PartitionCutoverResult cutover = await migrator.CutoverAsync(conn, spec, TimeSpan.FromSeconds(5), ct);
        Assert.False(cutover.AlreadyPartitioned);
        Assert.Equal("outbox_messages_legacy", cutover.LegacyTableName);
        Assert.Equal(4, cutover.VerifiedRowCount);

        // Verify live table is now declaratively partitioned (relkind = 'p') and data matches live mutations.
        string? relkind = await GetRelKindAsync(conn, schema, "outbox_messages", ct);
        Assert.Equal("p", relkind);

        Dictionary<Guid, string> rows = (await conn.QueryAsync<(Guid EventId, string AggregateId)>(
            new CommandDefinition($"""SELECT event_id, aggregate_id FROM "{schema}".outbox_messages;""", cancellationToken: ct)))
            .ToDictionary(static r => r.EventId, static r => r.AggregateId);

        Assert.Equal(4, rows.Count);
        Assert.Equal("seed-sep", rows[sepId]);
        Assert.Equal("seed-oct-v2", rows[octUpdateId]);
        Assert.DoesNotContain(octDeleteId, rows.Keys);
        Assert.Equal("seed-nov", rows[novId]);
        Assert.Equal("live-insert", rows[liveInsertId]);

        // Verify partition pruning targets only the queried month partition and SKIP LOCKED works.
        string plan = string.Join('\n', await conn.QueryAsync<string>(new CommandDefinition(
            $"""
            EXPLAIN (COSTS OFF)
            SELECT event_id FROM "{schema}".outbox_messages
            WHERE occurred_at >= '2026-11-01T00:00:00Z'::timestamptz
              AND occurred_at < '2026-12-01T00:00:00Z'::timestamptz
              AND processed_at IS NULL
            ORDER BY occurred_at, event_id
            LIMIT 10
            FOR UPDATE SKIP LOCKED;
            """,
            cancellationToken: ct)));
        Assert.Contains("outbox_messages_y2026m11", plan, StringComparison.Ordinal);
        Assert.DoesNotContain("outbox_messages_y2026m09", plan, StringComparison.Ordinal);

        // Idempotent re-expand & contract cleanup.
        PartitionExpandResult secondExpand = await migrator.ExpandAndBackfillAsync(conn, spec, null, ct);
        Assert.True(secondExpand.AlreadyPartitioned);

        Assert.True(await migrator.ContractAsync(conn, spec, ct));
        Assert.False(await migrator.ContractAsync(conn, spec, ct));
    }

    [Fact]
    public async Task ExpandAndBackfillAsync_FailsFastWhenInboundForeignKeyExists()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string schema = $"part_fk_{Guid.NewGuid():N}"[..16];

        await using NpgsqlConnection conn = await postgres.OpenAdminConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            $"""
            CREATE SCHEMA "{schema}";
            CREATE TABLE "{schema}".sub_orders (
                id uuid PRIMARY KEY,
                placed_at timestamptz NOT NULL
            );
            CREATE TABLE "{schema}".order_lines (
                id uuid PRIMARY KEY,
                sub_order_id uuid NOT NULL REFERENCES "{schema}".sub_orders(id)
            );
            """,
            cancellationToken: ct));

        var migrator = new MonthlyPartitionMigrator(
            new TestTimeProvider(new DateTimeOffset(2026, 11, 15, 10, 0, 0, TimeSpan.Zero)),
            NullLogger<MonthlyPartitionMigrator>.Instance);

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            migrator.ExpandAndBackfillAsync(
                conn,
                new PartitionedTableSpec(schema, "sub_orders", "placed_at", "id"),
                null,
                ct));

        Assert.Contains("order_lines", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExpandCutoverContract_AcceptsAndRebindsCompositeInboundAndSelfReferencingForeignKeys()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string schema = $"part_cfk_{Guid.NewGuid():N}"[..17];

        await using NpgsqlConnection conn = await postgres.OpenAdminConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            $"""
            CREATE SCHEMA "{schema}";
            CREATE TABLE "{schema}".journal_entries (
                id uuid PRIMARY KEY,
                posted_at timestamptz NOT NULL,
                reversed_entry_id uuid NULL,
                reversed_entry_posted_at timestamptz NULL,
                CONSTRAINT ak_je_posted_at_id UNIQUE (posted_at, id),
                CONSTRAINT ck_je_rev_pair CHECK ((reversed_entry_id IS NULL) = (reversed_entry_posted_at IS NULL)),
                CONSTRAINT fk_je_rev FOREIGN KEY (reversed_entry_posted_at, reversed_entry_id)
                    REFERENCES "{schema}".journal_entries (posted_at, id) ON DELETE RESTRICT
            );
            CREATE TABLE "{schema}".journal_lines (
                id uuid PRIMARY KEY,
                journal_entry_id uuid NOT NULL,
                journal_entry_posted_at timestamptz NOT NULL,
                CONSTRAINT fk_jl_entry FOREIGN KEY (journal_entry_posted_at, journal_entry_id)
                    REFERENCES "{schema}".journal_entries (posted_at, id) ON DELETE RESTRICT
            );
            """,
            cancellationToken: ct));

        Guid origId = Guid.CreateVersion7();
        Guid revId = Guid.CreateVersion7();
        DateTimeOffset origPostedAt = new(2026, 10, 10, 9, 0, 0, TimeSpan.Zero);
        DateTimeOffset revPostedAt = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);

        await conn.ExecuteAsync(new CommandDefinition(
            $"""
            INSERT INTO "{schema}".journal_entries (id, posted_at) VALUES (@OrigId, @OrigAt);
            INSERT INTO "{schema}".journal_entries (id, posted_at, reversed_entry_id, reversed_entry_posted_at)
            VALUES (@RevId, @RevAt, @OrigId, @OrigAt);
            INSERT INTO "{schema}".journal_lines (id, journal_entry_id, journal_entry_posted_at)
            VALUES (@LineId, @OrigId, @OrigAt);
            """,
            new { OrigId = origId, OrigAt = origPostedAt, RevId = revId, RevAt = revPostedAt, LineId = Guid.CreateVersion7() },
            cancellationToken: ct));

        var migrator = new MonthlyPartitionMigrator(
            new TestTimeProvider(new DateTimeOffset(2026, 11, 15, 10, 0, 0, TimeSpan.Zero)),
            NullLogger<MonthlyPartitionMigrator>.Instance);
        var spec = new PartitionedTableSpec(schema, "journal_entries", "posted_at", "id");

        PartitionExpandResult expand = await migrator.ExpandAndBackfillAsync(conn, spec, new PartitionExpandOptions(MonthsAhead: 2), ct);
        Assert.False(expand.AlreadyPartitioned);
        Assert.Equal(2, expand.RowsBackfilled);

        PartitionCutoverResult cutover = await migrator.CutoverAsync(conn, spec, TimeSpan.FromSeconds(5), ct);
        Assert.Equal(2, cutover.VerifiedRowCount);
        Assert.Equal("p", await GetRelKindAsync(conn, schema, "journal_entries", ct));

        // Verify both FKs now target the new partitioned journal_entries table (not journal_entries_legacy).
        string[] boundTargets = [.. await conn.QueryAsync<string>(new CommandDefinition(
            """
            SELECT con.conname || '->' || target.relname
            FROM pg_constraint con
            JOIN pg_class target ON target.oid = con.confrelid
            JOIN pg_namespace target_ns ON target_ns.oid = target.relnamespace
            WHERE con.contype = 'f' AND con.conparentid = 0 AND target_ns.nspname = @Schema
            ORDER BY con.conname;
            """,
            new { Schema = schema },
            cancellationToken: ct))];
        Assert.Equal(["fk_je_rev->journal_entries", "fk_jl_entry->journal_entries"], boundTargets);

        // Post-cutover valid insert succeeds and mismatched partition key is rejected.
        Guid newEntryId = Guid.CreateVersion7();
        DateTimeOffset newPostedAt = new(2026, 11, 16, 10, 0, 0, TimeSpan.Zero);
        await conn.ExecuteAsync(new CommandDefinition(
            $"""
            INSERT INTO "{schema}".journal_entries (id, posted_at) VALUES (@EntryId, @PostedAt);
            INSERT INTO "{schema}".journal_lines (id, journal_entry_id, journal_entry_posted_at)
            VALUES (@LineId, @EntryId, @PostedAt);
            """,
            new { EntryId = newEntryId, PostedAt = newPostedAt, LineId = Guid.CreateVersion7() },
            cancellationToken: ct));

        PostgresException fkEx = await Assert.ThrowsAsync<PostgresException>(() =>
            conn.ExecuteAsync(new CommandDefinition(
                $"""
                INSERT INTO "{schema}".journal_lines (id, journal_entry_id, journal_entry_posted_at)
                VALUES (@LineId, @EntryId, @WrongAt);
                """,
                new { LineId = Guid.CreateVersion7(), EntryId = newEntryId, WrongAt = newPostedAt.AddDays(1) },
                cancellationToken: ct)));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, fkEx.SqlState);

        Assert.True(await migrator.ContractAsync(conn, spec, ct));
    }

    [Fact]
    public async Task PartitionPreCreationJob_PreCreatesThreeMonthsAheadIdempotentlyAndAdvancesWithTimeProvider()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string schema = $"part_job_{Guid.NewGuid():N}"[..17];
        await CreateLiveOutboxTableAsync(schema, ct);

        await using NpgsqlConnection conn = await postgres.OpenAdminConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            $"""CREATE TABLE "{schema}".unpartitioned_table (id uuid PRIMARY KEY, created_at timestamptz NOT NULL);""",
            cancellationToken: ct));

        var clock = new TestTimeProvider(new DateTimeOffset(2026, 11, 15, 2, 0, 0, TimeSpan.Zero));
        var migrator = new MonthlyPartitionMigrator(clock, NullLogger<MonthlyPartitionMigrator>.Instance);
        PartitionedTableSpec outboxSpec = OrbitPartitionedTables.Outbox(schema);
        var unpartitionedSpec = new PartitionedTableSpec(schema, "unpartitioned_table", "created_at", "id");

        // Expand with 0 lookahead so only Nov 2026 exists at cutover, then let the recurring job pre-create 3 months ahead.
        await migrator.ExpandAndBackfillAsync(conn, outboxSpec, new PartitionExpandOptions(MonthsAhead: 0), ct);
        await migrator.CutoverAsync(conn, outboxSpec, null, ct);

        await using var dataSource = NpgsqlDataSource.Create(postgres.AdminConnectionString);
        await using var connectionFactory = new NpgsqlConnectionFactory(dataSource);

        var job = new PartitionPreCreationJob(
            connectionFactory,
            [outboxSpec, unpartitionedSpec],
            migrator,
            new PartitionPreCreationOptions { MonthsAhead = 3 },
            clock,
            NullLogger<PartitionPreCreationJob>.Instance);

        // First run at 2026-11-15: creates Dec 2026, Jan 2027, Feb 2027 (3 months ahead); skips unpartitioned table.
        PartitionPreCreationResult first = await job.ExecuteAsync(ct);
        Assert.Equal(2, first.TablesChecked);
        Assert.Equal(3, first.PartitionsCreated);
        Assert.Equal(3, first.CreatedByTable[outboxSpec.QualifiedName]);
        Assert.Equal(0, first.CreatedByTable[unpartitionedSpec.QualifiedName]);

        // Immediate re-run is 100% idempotent.
        PartitionPreCreationResult second = await job.ExecuteAsync(ct);
        Assert.Equal(0, second.PartitionsCreated);

        // Advance clock by 1 month to 2026-12-15 -> creates Mar 2027 partition.
        clock.Advance(TimeSpan.FromDays(30));
        PartitionPreCreationResult third = await job.ExecuteAsync(ct);
        Assert.Equal(1, third.PartitionsCreated);

        HashSet<string> partitions = await GetChildPartitionNamesAsync(conn, schema, "outbox_messages", ct);
        Assert.Contains("outbox_messages_y2026m11", partitions);
        Assert.Contains("outbox_messages_y2026m12", partitions);
        Assert.Contains("outbox_messages_y2027m01", partitions);
        Assert.Contains("outbox_messages_y2027m02", partitions);
        Assert.Contains("outbox_messages_y2027m03", partitions);
        Assert.Contains("outbox_messages_default", partitions);
    }

    private async Task CreateLiveOutboxTableAsync(string schema, CancellationToken ct)
    {
        await using NpgsqlConnection conn = await postgres.OpenAdminConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            $"""
            CREATE SCHEMA "{schema}";
            CREATE TABLE "{schema}".outbox_messages (
                event_id uuid PRIMARY KEY,
                type varchar(256) NOT NULL,
                version integer NOT NULL,
                occurred_at timestamptz NOT NULL,
                aggregate_id varchar(128) NOT NULL,
                aggregate_version bigint NOT NULL,
                payload jsonb NOT NULL,
                processed_at timestamptz NULL,
                quarantined_at timestamptz NULL
            );
            CREATE INDEX ix_outbox_messages_unprocessed
                ON "{schema}".outbox_messages (occurred_at, event_id)
                WHERE processed_at IS NULL AND quarantined_at IS NULL;
            """,
            cancellationToken: ct));
    }

    private async Task<Guid> InsertOutboxRowAsync(string schema, DateTimeOffset occurredAt, string aggregateId, CancellationToken ct)
    {
        Guid id = Guid.CreateVersion7();
        await using NpgsqlConnection conn = await postgres.OpenAdminConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            $"""
            INSERT INTO "{schema}".outbox_messages
                (event_id, type, version, occurred_at, aggregate_id, aggregate_version, payload)
            VALUES
                (@Id, 'orbit.test.event', 1, @OccurredAt, @AggregateId, 1, CAST(@Payload AS jsonb));
            """,
            new { Id = id, OccurredAt = occurredAt, AggregateId = aggregateId, Payload = "{}" },
            cancellationToken: ct));
        return id;
    }

    private static async Task<string?> GetRelKindAsync(NpgsqlConnection conn, string schema, string table, CancellationToken ct) =>
        await conn.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            """
            SELECT c.relkind::text
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = @Schema AND c.relname = @Table;
            """,
            new { Schema = schema, Table = table },
            cancellationToken: ct));

    private static async Task<HashSet<string>> GetChildPartitionNamesAsync(NpgsqlConnection conn, string schema, string parentTable, CancellationToken ct)
    {
        IEnumerable<string> names = await conn.QueryAsync<string>(new CommandDefinition(
            """
            SELECT child.relname
            FROM pg_inherits i
            JOIN pg_class parent ON parent.oid = i.inhparent
            JOIN pg_namespace pn ON pn.oid = parent.relnamespace
            JOIN pg_class child ON child.oid = i.inhrelid
            WHERE pn.nspname = @Schema AND parent.relname = @Parent;
            """,
            new { Schema = schema, Parent = parentTable },
            cancellationToken: ct));
        return [.. names];
    }
}
