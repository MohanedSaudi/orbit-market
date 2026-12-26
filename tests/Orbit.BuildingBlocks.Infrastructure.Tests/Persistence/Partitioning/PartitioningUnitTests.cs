using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.BuildingBlocks.Infrastructure.Persistence.Partitioning;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Persistence.Partitioning;

public sealed class PartitioningUnitTests
{
    [Fact]
    public void OrbitPartitionedTables_DefinesCanonicalPlatformTargets()
    {
        Assert.Equal("ordering.sub_orders", OrbitPartitionedTables.SubOrders.QualifiedName);
        Assert.Equal("placed_at", OrbitPartitionedTables.SubOrders.PartitionKeyColumn);
        Assert.Equal("id", OrbitPartitionedTables.SubOrders.PrimaryKeyColumn);
        Assert.True(OrbitPartitionedTables.SubOrders.CreateDefaultPartition);

        Assert.Equal("payments.journal_entries", OrbitPartitionedTables.JournalEntries.QualifiedName);
        Assert.Equal("posted_at", OrbitPartitionedTables.JournalEntries.PartitionKeyColumn);
        Assert.Equal("id", OrbitPartitionedTables.JournalEntries.PrimaryKeyColumn);

        PartitionedTableSpec outbox = OrbitPartitionedTables.Outbox("ordering");
        Assert.Equal("ordering.outbox_messages", outbox.QualifiedName);
        Assert.Equal("occurred_at", outbox.PartitionKeyColumn);
        Assert.Equal("event_id", outbox.PrimaryKeyColumn);
        Assert.Equal("outbox_messages_y2027m03", outbox.FormatPartitionName(2027, 3));
    }

    [Theory]
    [InlineData("Ordering", "sub_orders", "placed_at", "id")]
    [InlineData("ordering", "sub-orders", "placed_at", "id")]
    [InlineData("ordering", "sub_orders", "placed_at; DROP TABLE x", "id")]
    [InlineData("ordering", "very_long_table_name_that_exceeds_postgres_identifier_limit_suffix", "placed_at", "id")]
    public void PartitionedTableSpec_RejectsInvalidOrOverlongIdentifiers(
        string schema,
        string tableName,
        string partitionColumn,
        string pkColumn)
    {
        Assert.Throws<ArgumentException>(() =>
            new PartitionedTableSpec(schema, tableName, partitionColumn, pkColumn));
    }

    [Fact]
    public void PartitionMonthRange_ForLookahead_SpansYearRolloverWithExactUtcBounds()
    {
        var novCairo = new DateTimeOffset(2026, 11, 15, 23, 30, 0, TimeSpan.FromHours(2));

        IReadOnlyList<PartitionMonthRange> ranges = PartitionMonthRange.ForLookahead(novCairo, monthsAhead: 3);

        Assert.Equal(4, ranges.Count);
        Assert.Equal(new PartitionMonthRange(2026, 11), ranges[0]);
        Assert.Equal(new PartitionMonthRange(2026, 12), ranges[1]);
        Assert.Equal(new PartitionMonthRange(2027, 1), ranges[2]);
        Assert.Equal(new PartitionMonthRange(2027, 2), ranges[3]);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), ranges[1].StartUtc);
        Assert.Equal(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), ranges[1].EndUtc);
    }

    [Fact]
    public void Options_Validate_RejectsInvalidValues()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PartitionExpandOptions(MonthsAhead: -1).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new PartitionExpandOptions(BackfillBatchSize: 0).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new PartitionExpandOptions(LockTimeout: TimeSpan.Zero).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new PartitionPreCreationOptions { MonthsAhead = 0 }.Validate());
        Assert.Throws<ArgumentException>(() => new PartitionPreCreationOptions { CronExpression = " " }.Validate());
    }

    [Fact]
    public void AddOrbitPartitioning_RegistersMigratorJobAndSpecs()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOrbitPersistence();
        services.AddOrbitPartitioning([OrbitPartitionedTables.Outbox("ordering")]);

        Assert.Contains(services, d => d.ServiceType == typeof(MonthlyPartitionMigrator));
        Assert.Contains(services, d => d.ServiceType == typeof(PartitionPreCreationJob));
        Assert.Contains(services, d => d.ServiceType == typeof(PartitionedTableSpec));
    }

    [Fact]
    public void SqlBuilders_GenerateSafeCompositePkTriggersMonthlyBoundsAndFilteredIndexClones()
    {
        PartitionedTableSpec spec = OrbitPartitionedTables.Outbox("ordering");

        string shadowSql = MonthlyPartitionMigrator.BuildShadowTableSql(spec);
        Assert.Contains("""PRIMARY KEY ("occurred_at", "event_id")""", shadowSql, StringComparison.Ordinal);
        Assert.Contains("""PARTITION BY RANGE ("occurred_at")""", shadowSql, StringComparison.Ordinal);

        string partSql = MonthlyPartitionMigrator.BuildMonthlyPartitionSql(spec, spec.TableName, new PartitionMonthRange(2027, 2));
        Assert.Contains("""CREATE TABLE IF NOT EXISTS "ordering"."outbox_messages_y2027m02""", partSql, StringComparison.Ordinal);
        Assert.Contains("FOR VALUES FROM ('2027-02-01T00:00:00Z') TO ('2027-03-01T00:00:00Z')", partSql, StringComparison.Ordinal);

        string triggerSql = MonthlyPartitionMigrator.BuildDualWriteTriggerSql(spec, ["event_id", "occurred_at", "payload"]);
        Assert.Contains("""NEW."event_id", NEW."occurred_at", NEW."payload""", triggerSql, StringComparison.Ordinal);
        Assert.Contains("""ON CONFLICT ("occurred_at", "event_id") DO NOTHING""", triggerSql, StringComparison.Ordinal);

        string? partialClone = MonthlyPartitionMigrator.BuildCloneIndexSql(
            spec,
            "ix_outbox_messages_unprocessed",
            isUnique: false,
            includesPartitionKey: true,
            "CREATE INDEX ix_outbox_messages_unprocessed ON ordering.outbox_messages USING btree (occurred_at, event_id) WHERE (processed_at IS NULL)");
        Assert.Equal(
            """CREATE INDEX IF NOT EXISTS "ix_outbox_messages_unprocessed_part" ON "ordering"."outbox_messages_part" USING btree (occurred_at, event_id) WHERE (processed_at IS NULL);""",
            partialClone);

        string? incompatibleUnique = MonthlyPartitionMigrator.BuildCloneIndexSql(
            OrbitPartitionedTables.JournalEntries,
            "ux_journal_entries_idempotency_key",
            isUnique: true,
            includesPartitionKey: false,
            "CREATE UNIQUE INDEX ux_journal_entries_idempotency_key ON payments.journal_entries USING btree (idempotency_key)");
        Assert.Null(incompatibleUnique);
    }

    [Fact]
    public void IsPartitionCompatibleForeignKey_AcceptsCompositeKeyWithPartitionKeyAndPrimaryKeyOnly()
    {
        Assert.True(MonthlyPartitionMigrator.IsPartitionCompatibleForeignKey(
            ["placed_at", "id"],
            OrbitPartitionedTables.SubOrders));
        Assert.True(MonthlyPartitionMigrator.IsPartitionCompatibleForeignKey(
            ["id", "posted_at"],
            OrbitPartitionedTables.JournalEntries));

        Assert.False(MonthlyPartitionMigrator.IsPartitionCompatibleForeignKey(
            ["id"],
            OrbitPartitionedTables.SubOrders));
        Assert.False(MonthlyPartitionMigrator.IsPartitionCompatibleForeignKey(
            ["posted_at"],
            OrbitPartitionedTables.JournalEntries));
        Assert.False(MonthlyPartitionMigrator.IsPartitionCompatibleForeignKey(
            ["placed_at", "id", "store_id"],
            OrbitPartitionedTables.SubOrders));
    }
}
