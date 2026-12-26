using System.Reflection;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Orbit.BuildingBlocks.Infrastructure.Persistence.Partitioning;
using Orbit.Modules.Payments.Infrastructure.Persistence;
using Orbit.Modules.Payments.IntegrationTests.Fixtures;

namespace Orbit.Modules.Payments.IntegrationTests.Ledger;

[Collection(PaymentsIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class JournalEntryPartitionFkIntegrationTests(PaymentsIntegrationFixture fixture)
{
    [Fact]
    public async Task Migration0009_BackfillsAcrossImmutabilityTriggersSyncsAndCutsOverViaMonthlyPartitionMigrator()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDb = $"orbit_pay_part_{Guid.NewGuid():N}"[..24];
        NpgsqlConnectionStringBuilder adminCsb = new(fixture.ConnectionString) { Database = "postgres" };
        NpgsqlConnectionStringBuilder tempCsb = new(fixture.ConnectionString) { Database = tempDb };

        await using NpgsqlConnection adminConn = new(adminCsb.ConnectionString);
        await adminConn.OpenAsync(ct);
        await adminConn.ExecuteAsync(new CommandDefinition($"""CREATE DATABASE "{tempDb}";""", cancellationToken: ct));

        try
        {
            DbContextOptions<PaymentsDbContext> options = new DbContextOptionsBuilder<PaymentsDbContext>()
                .UseNpgsql(tempCsb.ConnectionString, npgsql =>
                    npgsql.MigrationsHistoryTable("__ef_migrations_history", PaymentsDbContext.SchemaName))
                .Options;

            await using PaymentsDbContext db = new(options, fixture.Clock);

            // Apply 0001..0008 explicitly (EF Core short-ID FindMigrationId rejects "0008_..."),
            // seed an original + reversal journal entry, then apply 0009 via real Database.MigrateAsync().
            await ApplyMigrationsBeforeAsync(db, "0009_MakeJournalEntryFksPartitionReady", ct);

            await using NpgsqlConnection tempConn = new(tempCsb.ConnectionString);
            await tempConn.OpenAsync(ct);

            Guid debitAcct = Guid.CreateVersion7();
            Guid creditAcct = Guid.CreateVersion7();
            Guid origEntryId = Guid.CreateVersion7();
            Guid revEntryId = Guid.CreateVersion7();
            DateTimeOffset origPostedAt = new(2026, 10, 14, 9, 0, 0, TimeSpan.Zero);
            DateTimeOffset revPostedAt = new(2026, 11, 1, 9, 0, 0, TimeSpan.Zero);

            await tempConn.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO payments.ledger_accounts (id, code, name, account_type, currency_code, created_at)
                VALUES
                    (@DebitAcct, 'CASH:EGP', 'Platform Cash', 'Asset', 'EGP', @Now),
                    (@CreditAcct, 'ESCROW:EGP', 'Escrow', 'Liability', 'EGP', @Now);
                """,
                new { DebitAcct = debitAcct, CreditAcct = creditAcct, Now = origPostedAt },
                cancellationToken: ct));

            await InsertBalancedEntryPre0009Async(tempConn, origEntryId, debitAcct, creditAcct, null, origPostedAt, "je-orig", ct);
            await InsertBalancedEntryPre0009Async(tempConn, revEntryId, creditAcct, debitAcct, origEntryId, revPostedAt, "je-rev", ct);

            // Apply 0009 via real EF Core MigrateAsync() (disables immutability triggers during backfill, re-enables them immediately).
            await db.Database.MigrateAsync(ct);

            // Verify backfill values.
            DateTime revParentAt = await tempConn.QuerySingleAsync<DateTime>(new CommandDefinition(
                "SELECT reversed_entry_posted_at FROM payments.journal_entries WHERE id = @Id;",
                new { Id = revEntryId },
                cancellationToken: ct));
            Assert.Equal(origPostedAt, new DateTimeOffset(DateTime.SpecifyKind(revParentAt, DateTimeKind.Utc), TimeSpan.Zero));

            DateTime[] linePostedAts = [.. await tempConn.QueryAsync<DateTime>(new CommandDefinition(
                "SELECT journal_entry_posted_at FROM payments.journal_lines WHERE journal_entry_id = @Id;",
                new { Id = origEntryId },
                cancellationToken: ct))];
            Assert.Equal(2, linePostedAts.Length);
            Assert.All(linePostedAts, ts => Assert.Equal(origPostedAt, new DateTimeOffset(DateTime.SpecifyKind(ts, DateTimeKind.Utc), TimeSpan.Zero)));

            // Verify immutability triggers were re-enabled.
            PostgresException immutEntryEx = await Assert.ThrowsAsync<PostgresException>(() =>
                tempConn.ExecuteAsync(new CommandDefinition(
                    "UPDATE payments.journal_entries SET description = 'tamper' WHERE id = @Id;",
                    new { Id = origEntryId },
                    cancellationToken: ct)));
            Assert.Equal(PostgresErrorCodes.CheckViolation, immutEntryEx.SqlState);

            PostgresException immutLineEx = await Assert.ThrowsAsync<PostgresException>(() =>
                tempConn.ExecuteAsync(new CommandDefinition(
                    "UPDATE payments.journal_lines SET memo = 'tamper' WHERE journal_entry_id = @Id;",
                    new { Id = origEntryId },
                    cancellationToken: ct)));
            Assert.Equal(PostgresErrorCodes.CheckViolation, immutLineEx.SqlState);

            // Verify no single-column inbound FK remains on payments.journal_entries.
            string[] singleColFks = [.. await tempConn.QueryAsync<string>(new CommandDefinition(
                """
                SELECT con.conname
                FROM pg_constraint con
                JOIN pg_class target ON target.oid = con.confrelid
                JOIN pg_namespace target_ns ON target_ns.oid = target.relnamespace
                WHERE con.contype = 'f'
                  AND con.conparentid = 0
                  AND target_ns.nspname = 'payments'
                  AND target.relname = 'journal_entries'
                  AND array_length(con.confkey, 1) < 2;
                """,
                cancellationToken: ct))];
            Assert.Empty(singleColFks);

            // Verify raw inserts omitting denormalized timestamps auto-populate via triggers.
            Guid triggerEntryId = Guid.CreateVersion7();
            Guid triggerRevId = Guid.CreateVersion7();
            DateTimeOffset triggerAt = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);
            await InsertBalancedEntryPre0009Async(tempConn, triggerEntryId, debitAcct, creditAcct, null, triggerAt, "je-trig", ct);
            await InsertBalancedEntryPre0009Async(tempConn, triggerRevId, creditAcct, debitAcct, triggerEntryId, triggerAt.AddHours(1), "je-trig-rev", ct);

            DateTime trigRevAt = await tempConn.QuerySingleAsync<DateTime>(new CommandDefinition(
                "SELECT reversed_entry_posted_at FROM payments.journal_entries WHERE id = @Id;",
                new { Id = triggerRevId },
                cancellationToken: ct));
            Assert.Equal(triggerAt, new DateTimeOffset(DateTime.SpecifyKind(trigRevAt, DateTimeKind.Utc), TimeSpan.Zero));

            // Verify check constraint rejects half-null reversed pair (nonexistent reversed_entry_id).
            PostgresException pairEx = await Assert.ThrowsAsync<PostgresException>(() =>
                InsertBalancedEntryPre0009Async(tempConn, Guid.CreateVersion7(), debitAcct, creditAcct, Guid.CreateVersion7(), triggerAt, "je-bad-rev", ct));
            Assert.Equal(PostgresErrorCodes.CheckViolation, pairEx.SqlState);

            // Verify MonthlyPartitionMigrator expand + cutover + contract succeeds cleanly.
            var partitionMigrator = new MonthlyPartitionMigrator(fixture.Clock, NullLogger<MonthlyPartitionMigrator>.Instance);
            PartitionExpandResult expand = await partitionMigrator.ExpandAndBackfillAsync(
                tempConn, OrbitPartitionedTables.JournalEntries, new PartitionExpandOptions(MonthsAhead: 2), ct);
            Assert.False(expand.AlreadyPartitioned);
            Assert.Equal(4, expand.RowsBackfilled);

            PartitionCutoverResult cutover = await partitionMigrator.CutoverAsync(
                tempConn, OrbitPartitionedTables.JournalEntries, TimeSpan.FromSeconds(5), ct);
            Assert.Equal(4, cutover.VerifiedRowCount);

            string? relkind = await tempConn.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
                """
                SELECT c.relkind::text
                FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = 'payments' AND c.relname = 'journal_entries';
                """,
                cancellationToken: ct));
            Assert.Equal("p", relkind);

            // Post-cutover insert omitting denormalized timestamps succeeds against partitioned table.
            Guid postCutoverId = Guid.CreateVersion7();
            DateTimeOffset postCutoverAt = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
            await using (NpgsqlTransaction tx = await tempConn.BeginTransactionAsync(ct))
            {
                await tempConn.ExecuteAsync(new CommandDefinition(
                    """
                    INSERT INTO payments.journal_entries (id, reference_type, reference_id, idempotency_key, description, currency_code, posted_at)
                    VALUES (@Id, 'PostCutover', 'ref', 'je-post-cutover', 'Post-cutover insert', 'EGP', @At);
                    INSERT INTO payments.journal_lines (id, journal_entry_id, ledger_account_id, debit_minor_units, credit_minor_units, currency_code)
                    VALUES
                        (@L1, @Id, @DebitAcct, 500, 0, 'EGP'),
                        (@L2, @Id, @CreditAcct, 0, 500, 'EGP');
                    """,
                    new { Id = postCutoverId, At = postCutoverAt, L1 = Guid.CreateVersion7(), L2 = Guid.CreateVersion7(), DebitAcct = debitAcct, CreditAcct = creditAcct },
                    transaction: tx,
                    cancellationToken: ct));
                await tx.CommitAsync(ct);
            }

            Assert.True(await partitionMigrator.ContractAsync(tempConn, OrbitPartitionedTables.JournalEntries, ct));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await adminConn.ExecuteAsync(new CommandDefinition($"""DROP DATABASE IF EXISTS "{tempDb}" WITH (FORCE);""", cancellationToken: ct));
        }
    }

    private static async Task InsertBalancedEntryPre0009Async(
        NpgsqlConnection conn,
        Guid entryId,
        Guid debitAccountId,
        Guid creditAccountId,
        Guid? reversedEntryId,
        DateTimeOffset postedAt,
        string idempotencyKey,
        CancellationToken ct)
    {
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO payments.journal_entries
                (id, reference_type, reference_id, idempotency_key, description, currency_code, reversed_entry_id, posted_at)
            VALUES
                (@Id, 'Test', 'ref-1', @Key, 'Seed entry', 'EGP', @ReversedId, @PostedAt);
            INSERT INTO payments.journal_lines
                (id, journal_entry_id, ledger_account_id, debit_minor_units, credit_minor_units, currency_code)
            VALUES
                (@L1, @Id, @DebitAcct, 1000, 0, 'EGP'),
                (@L2, @Id, @CreditAcct, 0, 1000, 'EGP');
            """,
            new
            {
                Id = entryId,
                Key = idempotencyKey,
                ReversedId = reversedEntryId,
                PostedAt = postedAt,
                L1 = Guid.CreateVersion7(),
                L2 = Guid.CreateVersion7(),
                DebitAcct = debitAccountId,
                CreditAcct = creditAccountId,
            },
            transaction: tx,
            cancellationToken: ct));
        await tx.CommitAsync(ct);
    }

    private static async Task ApplyMigrationsBeforeAsync(PaymentsDbContext db, string stopBeforeMigrationId, CancellationToken ct)
    {
        IMigrationsAssembly migrationsAssembly = db.GetService<IMigrationsAssembly>();
        IMigrationsSqlGenerator sqlGenerator = db.GetService<IMigrationsSqlGenerator>();
        IHistoryRepository historyRepository = db.GetService<IHistoryRepository>();
        ICurrentDbContext currentDbContext = db.GetService<ICurrentDbContext>();

        await db.Database.ExecuteSqlRawAsync(
            """CREATE SCHEMA IF NOT EXISTS "payments";""",
            ct);
        await db.Database.ExecuteSqlRawAsync(historyRepository.GetCreateIfNotExistsScript(), ct);

        foreach ((string id, TypeInfo typeInfo) in migrationsAssembly.Migrations.OrderBy(static m => m.Key, StringComparer.Ordinal))
        {
            if (string.Equals(id, stopBeforeMigrationId, StringComparison.Ordinal))
            {
                break;
            }

            Migration migration = migrationsAssembly.CreateMigration(typeInfo, currentDbContext.Context.Database.ProviderName!);
            IReadOnlyList<MigrationCommand> commands = sqlGenerator.Generate(migration.UpOperations);
            foreach (MigrationCommand command in commands)
            {
                await db.Database.ExecuteSqlRawAsync(command.CommandText, ct);
            }

            await db.Database.ExecuteSqlRawAsync(
                historyRepository.GetInsertScript(new HistoryRow(id, ProductInfo.GetVersion())),
                ct);
        }
    }
}
