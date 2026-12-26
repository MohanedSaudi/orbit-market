using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

using Orbit.BuildingBlocks.Infrastructure.Persistence.Partitioning;
using Orbit.Modules.Payments.Infrastructure.Persistence;
using Orbit.Modules.Payments.Infrastructure.Persistence.Migrations;

namespace Orbit.Modules.Payments.IntegrationTests.Ledger;

public sealed class JournalEntryPartitionFkMigrationTests
{
    [Fact]
    public void PaymentsDbContext_HasNoPendingModelChanges_AndUsesCompositeJournalEntryForeignKeysOnly()
    {
        PaymentsDbContextFactory factory = new();
        using PaymentsDbContext dbContext = factory.CreateDbContext([]);

        AssertNoPendingModelChanges(dbContext);

        IEntityType journalEntryEntity = dbContext.Model.FindEntityType("Orbit.Modules.Payments.Domain.Ledger.JournalEntry")!;
        Assert.Contains(
            journalEntryEntity.GetKeys(),
            key => key.GetName() == "ak_journal_entries_posted_at_id"
                && key.Properties.Select(p => p.GetColumnName()).SequenceEqual(["posted_at", "id"]));

        IForeignKey[] inboundFks =
        [
            .. dbContext.Model.GetEntityTypes()
                .SelectMany(e => e.GetForeignKeys())
                .Where(fk => fk.PrincipalEntityType == journalEntryEntity),
        ];

        Assert.Equal(2, inboundFks.Length);
        Assert.All(inboundFks, fk =>
        {
            string[] principalColumns = [.. fk.PrincipalKey.Properties.Select(p => p.GetColumnName())];
            Assert.True(
                MonthlyPartitionMigrator.IsPartitionCompatibleForeignKey(principalColumns, OrbitPartitionedTables.JournalEntries),
                $"FK '{fk.GetConstraintName()}' references [{string.Join(", ", principalColumns)}], which is not partition-compatible.");
        });
    }

    [Fact]
    public void Migration0009_GeneratesBackfillTriggersAndCompositeFksWithoutSingleColumnInboundFk()
    {
        PaymentsDbContextFactory factory = new();
        using PaymentsDbContext dbContext = factory.CreateDbContext([]);

        IMigrationsSqlGenerator sqlGenerator = dbContext.GetService<IMigrationsSqlGenerator>();
        MakeJournalEntryFksPartitionReady migration = new();
        IReadOnlyList<MigrationCommand> commands = sqlGenerator.Generate(
            migration.UpOperations,
            dbContext.Model);
        string sql = string.Join('\n', commands.Select(c => c.CommandText));

        Assert.Contains("ak_journal_entries_posted_at_id", sql, StringComparison.Ordinal);
        Assert.Contains("UNIQUE (posted_at, id)", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("DISABLE TRIGGER trg_journal_entries_immutable", sql, StringComparison.Ordinal);
        Assert.Contains("ENABLE TRIGGER trg_journal_entries_immutable", sql, StringComparison.Ordinal);
        Assert.Contains("DISABLE TRIGGER trg_journal_lines_immutable", sql, StringComparison.Ordinal);
        Assert.Contains("ENABLE TRIGGER trg_journal_lines_immutable", sql, StringComparison.Ordinal);
        Assert.Contains("reversed_entry_posted_at", sql, StringComparison.Ordinal);
        Assert.Contains("journal_entry_posted_at", sql, StringComparison.Ordinal);
        Assert.Contains("ck_journal_entries_reversed_entry_pair", sql, StringComparison.Ordinal);
        Assert.Contains("trg_journal_entries_sync_reversed_posted_at", sql, StringComparison.Ordinal);
        Assert.Contains("trg_journal_lines_sync_entry_posted_at", sql, StringComparison.Ordinal);
        Assert.Contains("DROP CONSTRAINT \"FK_journal_entries_journal_entries_reversed_entry_id\"", sql, StringComparison.Ordinal);
        Assert.Contains("DROP CONSTRAINT \"FK_journal_lines_journal_entries_journal_entry_id\"", sql, StringComparison.Ordinal);
        Assert.Contains("fk_journal_entries_reversed_posted_at_id", sql, StringComparison.Ordinal);
        Assert.Contains("fk_journal_lines_entry_posted_at_id", sql, StringComparison.Ordinal);
        Assert.Contains("REFERENCES payments.journal_entries (posted_at, id)", sql, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertNoPendingModelChanges(PaymentsDbContext dbContext)
    {
        IMigrationsAssembly migrationsAssembly = dbContext.GetService<IMigrationsAssembly>();
        IModelRuntimeInitializer modelRuntimeInitializer = dbContext.GetService<IModelRuntimeInitializer>();
        IDesignTimeModel designTimeModel = dbContext.GetService<IDesignTimeModel>();
        IMigrationsModelDiffer differ = dbContext.GetService<IMigrationsModelDiffer>();
        IRelationalModel? snapshotModel = migrationsAssembly.ModelSnapshot is null
            ? null
            : modelRuntimeInitializer.Initialize(migrationsAssembly.ModelSnapshot.Model).GetRelationalModel();
        IReadOnlyList<MigrationOperation> diffs = differ.GetDifferences(snapshotModel, designTimeModel.Model.GetRelationalModel());
        Assert.True(
            diffs.Count == 0,
            "Pending EF Core model changes detected: " + string.Join("; ", diffs.Select(d => d.ToString())));
    }
}
