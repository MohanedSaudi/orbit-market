using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.Infrastructure.Persistence;
using Orbit.Modules.Payments.IntegrationTests.Fixtures;

namespace Orbit.Modules.Payments.IntegrationTests;

[Collection(PaymentsIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class LedgerBalanceTriggerIntegrationTests(PaymentsIntegrationFixture fixture)
{
    private static Money Egp(long piastres) => Money.FromMinorUnits(piastres, Currency.Egp).Value;

    [Fact]
    public async Task PaymentsDbContext_HasNoPendingModelChanges()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using AsyncServiceScope scope = fixture.CreateScope();
        PaymentsDbContext dbContext = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();

        Assert.False(dbContext.Database.HasPendingModelChanges());
        IEnumerable<string> pendingMigrations = await dbContext.Database.GetPendingMigrationsAsync(ct);
        Assert.Empty(pendingMigrations);
    }

    [Fact]
    public async Task BalancedJournalEntry_CommitsCleanly_AndLeavesHotLedgerAccountsUntouched()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        (LedgerAccountId cashId, LedgerAccountId escrowId) = await SeedPlatformAccountsAsync(ct);

        uint cashXminBefore = await GetLedgerAccountXminAsync(cashId.Value, ct);
        uint escrowXminBefore = await GetLedgerAccountXminAsync(escrowId.Value, ct);

        JournalEntryId originalId;
        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IJournalEntryRepository repo = scope.ServiceProvider.GetRequiredService<IJournalEntryRepository>();
            IPaymentsUnitOfWork uow = scope.ServiceProvider.GetRequiredService<IPaymentsUnitOfWork>();

            JournalEntry entry = JournalEntry.Post(
                "PaymentCapture",
                "order-group-100",
                "capture:order-group-100",
                "Capture buyer payment into escrow",
                [
                    JournalLineInput.Debit(cashId, Egp(20_000), "Gateway cash"),
                    JournalLineInput.Credit(escrowId, Egp(20_000), "Buyer escrow liability"),
                ],
                fixture.Clock).Value;
            originalId = entry.Id;

            await using IUnitOfWorkTransaction tx = await uow.BeginTransactionAsync(ct);
            await repo.AddAsync(entry, ct);
            await tx.CommitAsync(ct);
        }

        // Post an append-only reversal in a second transaction.
        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IJournalEntryRepository repo = scope.ServiceProvider.GetRequiredService<IJournalEntryRepository>();
            IPaymentsUnitOfWork uow = scope.ServiceProvider.GetRequiredService<IPaymentsUnitOfWork>();

            JournalEntry original = (await repo.GetByIdAsync(originalId, ct))!;
            JournalEntry reversal = original.CreateReversal("reverse:order-group-100", "Buyer refund", fixture.Clock).Value;

            await using IUnitOfWorkTransaction tx = await uow.BeginTransactionAsync(ct);
            await repo.AddAsync(reversal, ct);
            await tx.CommitAsync(ct);
        }

        // Hot accounts MUST NOT have been updated (identical xmin).
        uint cashXminAfter = await GetLedgerAccountXminAsync(cashId.Value, ct);
        uint escrowXminAfter = await GetLedgerAccountXminAsync(escrowId.Value, ct);
        Assert.Equal(cashXminBefore, cashXminAfter);
        Assert.Equal(escrowXminBefore, escrowXminAfter);

        // Verify reversal integration event staged in outbox.
        await using NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct);
        int reversalOutboxCount = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM payments.outbox_messages WHERE type = @Type;",
            new { Type = PaymentsEventTypes.LedgerReversalPosted },
            cancellationToken: ct));
        Assert.Equal(1, reversalOutboxCount);
    }

    [Fact]
    public async Task UnbalancedJournalEntry_IsBlockedAtCommitByBalanceCheckTrigger()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        (LedgerAccountId cashId, LedgerAccountId escrowId) = await SeedPlatformAccountsAsync(ct);

        await using NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct);
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(ct);

        Guid entryId = Guid.CreateVersion7();
        await InsertRawJournalEntryAsync(conn, tx, entryId, "idem-unbalanced", "EGP", ct);
        await InsertRawJournalLineAsync(conn, tx, entryId, cashId.Value, debit: 10_000, credit: 0, "EGP", ct);
        await InsertRawJournalLineAsync(conn, tx, entryId, escrowId.Value, debit: 0, credit: 9_999, "EGP", ct);

        PostgresException ex = await Assert.ThrowsAsync<PostgresException>(() => tx.CommitAsync(ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, ex.SqlState);
        Assert.Contains("unbalanced", ex.MessageText, StringComparison.OrdinalIgnoreCase);

        int persistedEntries = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM payments.journal_entries WHERE id = @Id;",
            new { Id = entryId },
            cancellationToken: ct));
        Assert.Equal(0, persistedEntries);
    }

    [Fact]
    public async Task JournalEntryWithZeroOrSingleLine_IsBlockedAtCommitByBalanceCheckTrigger()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        (LedgerAccountId cashId, _) = await SeedPlatformAccountsAsync(ct);

        // Zero lines.
        await using (NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct))
        await using (NpgsqlTransaction tx = await conn.BeginTransactionAsync(ct))
        {
            Guid entryId = Guid.CreateVersion7();
            await InsertRawJournalEntryAsync(conn, tx, entryId, "idem-zero-lines", "EGP", ct);

            PostgresException ex = await Assert.ThrowsAsync<PostgresException>(() => tx.CommitAsync(ct));
            Assert.Equal(PostgresErrorCodes.CheckViolation, ex.SqlState);
            Assert.Contains("at least 2 lines", ex.MessageText, StringComparison.OrdinalIgnoreCase);
        }

        // Single line.
        await using (NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct))
        await using (NpgsqlTransaction tx = await conn.BeginTransactionAsync(ct))
        {
            Guid entryId = Guid.CreateVersion7();
            await InsertRawJournalEntryAsync(conn, tx, entryId, "idem-one-line", "EGP", ct);
            await InsertRawJournalLineAsync(conn, tx, entryId, cashId.Value, debit: 5_000, credit: 0, "EGP", ct);

            PostgresException ex = await Assert.ThrowsAsync<PostgresException>(() => tx.CommitAsync(ct));
            Assert.Equal(PostgresErrorCodes.CheckViolation, ex.SqlState);
        }
    }

    [Fact]
    public async Task JournalEntryWithMismatchedCurrency_IsBlockedAtCommitByBalanceCheckTrigger()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        (LedgerAccountId cashId, LedgerAccountId escrowId) = await SeedPlatformAccountsAsync(ct);

        await using NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct);
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(ct);

        Guid entryId = Guid.CreateVersion7();
        await InsertRawJournalEntryAsync(conn, tx, entryId, "idem-currency-mismatch", "EGP", ct);
        await InsertRawJournalLineAsync(conn, tx, entryId, cashId.Value, debit: 5_000, credit: 0, "EGP", ct);
        await InsertRawJournalLineAsync(conn, tx, entryId, escrowId.Value, debit: 0, credit: 5_000, "SAR", ct);

        PostgresException ex = await Assert.ThrowsAsync<PostgresException>(() => tx.CommitAsync(ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, ex.SqlState);
        Assert.Contains("currency", ex.MessageText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UpdateOrDeleteOnJournalEntriesOrLines_IsBlockedByImmutabilityTrigger()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        (LedgerAccountId cashId, LedgerAccountId escrowId) = await SeedPlatformAccountsAsync(ct);

        JournalEntryId entryId;
        JournalLineId lineId;
        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IJournalEntryRepository repo = scope.ServiceProvider.GetRequiredService<IJournalEntryRepository>();
            IPaymentsUnitOfWork uow = scope.ServiceProvider.GetRequiredService<IPaymentsUnitOfWork>();

            JournalEntry entry = JournalEntry.Post(
                "PaymentCapture",
                "order-immutable-1",
                "capture:order-immutable-1",
                "Immutable entry",
                [
                    JournalLineInput.Debit(cashId, Egp(3_000)),
                    JournalLineInput.Credit(escrowId, Egp(3_000)),
                ],
                fixture.Clock).Value;
            entryId = entry.Id;
            lineId = entry.Lines[0].Id;

            await using IUnitOfWorkTransaction tx = await uow.BeginTransactionAsync(ct);
            await repo.AddAsync(entry, ct);
            await tx.CommitAsync(ct);
        }

        await using NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct);

        PostgresException updateEntryEx = await Assert.ThrowsAsync<PostgresException>(() =>
            conn.ExecuteAsync(new CommandDefinition(
                "UPDATE payments.journal_entries SET description = 'Tampered' WHERE id = @Id;",
                new { Id = entryId.Value },
                cancellationToken: ct)));
        Assert.Equal(PostgresErrorCodes.CheckViolation, updateEntryEx.SqlState);

        PostgresException deleteEntryEx = await Assert.ThrowsAsync<PostgresException>(() =>
            conn.ExecuteAsync(new CommandDefinition(
                "DELETE FROM payments.journal_entries WHERE id = @Id;",
                new { Id = entryId.Value },
                cancellationToken: ct)));
        Assert.Equal(PostgresErrorCodes.CheckViolation, deleteEntryEx.SqlState);

        PostgresException updateLineEx = await Assert.ThrowsAsync<PostgresException>(() =>
            conn.ExecuteAsync(new CommandDefinition(
                "UPDATE payments.journal_lines SET debit_minor_units = 1 WHERE id = @Id;",
                new { Id = lineId.Value },
                cancellationToken: ct)));
        Assert.Equal(PostgresErrorCodes.CheckViolation, updateLineEx.SqlState);

        PostgresException deleteLineEx = await Assert.ThrowsAsync<PostgresException>(() =>
            conn.ExecuteAsync(new CommandDefinition(
                "DELETE FROM payments.journal_lines WHERE id = @Id;",
                new { Id = lineId.Value },
                cancellationToken: ct)));
        Assert.Equal(PostgresErrorCodes.CheckViolation, deleteLineEx.SqlState);
    }

    [Fact]
    public async Task PaymentIntent_PersistsLifecycleAndOutbox_AndDbConstraintBlocksExcessRefund()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        PaymentIntentId intentId;
        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IPaymentIntentRepository repo = scope.ServiceProvider.GetRequiredService<IPaymentIntentRepository>();
            IPaymentsUnitOfWork uow = scope.ServiceProvider.GetRequiredService<IPaymentsUnitOfWork>();

            PaymentIntent intent = PaymentIntent.Create(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                Egp(12_000),
                PaymentMethod.Meeza,
                CaptureMode.CaptureAtCheckout,
                "idem-pi-db-1",
                fixture.Clock).Value;

            Assert.True(intent.Capture(Egp(12_000), ProviderReference.Create("Paymob", "tx-500").Value, fixture.Clock).IsSuccess);
            Assert.True(intent.Refund(Egp(5_000), "Partial return", ProviderReference.Create("Paymob", "ref-500").Value, fixture.Clock).IsSuccess);
            intentId = intent.Id;

            await using IUnitOfWorkTransaction tx = await uow.BeginTransactionAsync(ct);
            await repo.AddAsync(intent, ct);
            await tx.CommitAsync(ct);
        }

        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IPaymentsApi api = scope.ServiceProvider.GetRequiredService<IPaymentsApi>();
            PaymentIntentDto? dto = await api.GetPaymentIntentAsync(intentId.Value, ct);

            Assert.NotNull(dto);
            Assert.Equal(12_000, dto.CapturedAmountMinorUnits);
            Assert.Equal(5_000, dto.RefundedAmountMinorUnits);
            Assert.Equal("PartiallyRefunded", dto.Status);
            Assert.Equal("Paymob", dto.ProviderName);
        }

        // Defense-in-depth DB check constraint also rejects refunded > captured on raw SQL.
        await using NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct);
        PostgresException checkEx = await Assert.ThrowsAsync<PostgresException>(() =>
            conn.ExecuteAsync(new CommandDefinition(
                "UPDATE payments.payment_intents SET refunded_amount_minor_units = 12001 WHERE id = @Id;",
                new { Id = intentId.Value },
                cancellationToken: ct)));
        Assert.Equal(PostgresErrorCodes.CheckViolation, checkEx.SqlState);
    }

    private async Task<(LedgerAccountId CashId, LedgerAccountId EscrowId)> SeedPlatformAccountsAsync(CancellationToken ct)
    {
        await using AsyncServiceScope scope = fixture.CreateScope();
        ILedgerAccountRepository repo = scope.ServiceProvider.GetRequiredService<ILedgerAccountRepository>();
        IPaymentsUnitOfWork uow = scope.ServiceProvider.GetRequiredService<IPaymentsUnitOfWork>();

        LedgerAccount cash = LedgerAccount.Create(
            "ASSET:PLATFORM_CASH:EGP",
            "Platform Cash (EGP)",
            AccountType.Asset,
            Currency.Egp,
            ownerId: null,
            fixture.Clock).Value;

        LedgerAccount escrow = LedgerAccount.Create(
            "LIABILITY:ESCROW:EGP",
            "Buyer Escrow Liability (EGP)",
            AccountType.Liability,
            Currency.Egp,
            ownerId: null,
            fixture.Clock).Value;

        await using IUnitOfWorkTransaction tx = await uow.BeginTransactionAsync(ct);
        await repo.AddAsync(cash, ct);
        await repo.AddAsync(escrow, ct);
        await tx.CommitAsync(ct);

        return (cash.Id, escrow.Id);
    }

    private async Task<uint> GetLedgerAccountXminAsync(Guid accountId, CancellationToken ct)
    {
        await using NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct);
        return await conn.QuerySingleAsync<uint>(new CommandDefinition(
            "SELECT xmin::text::bigint FROM payments.ledger_accounts WHERE id = @Id;",
            new { Id = accountId },
            cancellationToken: ct));
    }

    private static Task<int> InsertRawJournalEntryAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        Guid entryId,
        string idempotencyKey,
        string currencyCode,
        CancellationToken ct) =>
        conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO payments.journal_entries
                (id, reference_type, reference_id, idempotency_key, description, currency_code, reversed_entry_id, posted_at)
            VALUES
                (@Id, 'RawTest', 'raw-ref', @IdempotencyKey, 'Raw SQL trigger test', @CurrencyCode, NULL, now());
            """,
            new { Id = entryId, IdempotencyKey = idempotencyKey, CurrencyCode = currencyCode },
            transaction: tx,
            cancellationToken: ct));

    private static Task<int> InsertRawJournalLineAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        Guid entryId,
        Guid accountId,
        long debit,
        long credit,
        string currencyCode,
        CancellationToken ct) =>
        conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO payments.journal_lines
                (id, journal_entry_id, ledger_account_id, debit_minor_units, credit_minor_units, currency_code, memo)
            VALUES
                (@Id, @EntryId, @AccountId, @Debit, @Credit, @CurrencyCode, NULL);
            """,
            new
            {
                Id = Guid.CreateVersion7(),
                EntryId = entryId,
                AccountId = accountId,
                Debit = debit,
                Credit = credit,
                CurrencyCode = currencyCode,
            },
            transaction: tx,
            cancellationToken: ct));
}
