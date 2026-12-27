using Dapper;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Ledger;
using Orbit.Modules.Payments.Application.Ledger.ReleaseEscrow;
using Orbit.Modules.Payments.Application.Ledger.ReverseEntry;
using Orbit.Modules.Payments.Application.Payouts;
using Orbit.Modules.Payments.Application.Payouts.ApprovePayoutBatch;
using Orbit.Modules.Payments.Application.Payouts.BuildPayoutBatch;
using Orbit.Modules.Payments.Application.Payouts.ChangeBankDetails;
using Orbit.Modules.Payments.Application.Payouts.ReviewPayoutBatch;
using Orbit.Modules.Payments.Application.Payouts.SendPayouts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.Payouts;
using Orbit.Modules.Payments.IntegrationTests.Fixtures;

namespace Orbit.Modules.Payments.IntegrationTests.Payouts;

[Collection(PaymentsIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class BuildPayoutBatchOpenBatchExclusionTests(PaymentsIntegrationFixture fixture)
{
    private const string ValidEgyptIban1 = "EG380019000500000000263180002";
    private const string ValidEgyptIban2 = "EG110019000500000000263180003";

    [Theory]
    [InlineData("Built")]
    [InlineData("Reviewed")]
    [InlineData("Approved")]
    [InlineData("Sending")]
    public async Task BuildPayoutBatch_ExcludesAlreadyBatchedBalance_WhilePriorBatchIsOpen(string openStatus)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid vendorId = Guid.CreateVersion7();
        Guid reviewer = Guid.CreateVersion7();
        Guid approver = Guid.CreateVersion7();
        DateTimeOffset day1 = new(2026, 12, 10, 1, 0, 0, TimeSpan.Zero);

        fixture.Clock.SetUtcNow(day1.AddHours(-80));
        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            Assert.True((await dispatcher.SendAsync(
                new ChangeBankDetailsCommand(vendorId, vendorId, "Nile Goods", "Banque Misr", ValidEgyptIban1, "BMISEGCX", "EGP"), ct)).IsSuccess);
        }

        fixture.Clock.SetUtcNow(day1);
        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            Assert.True((await dispatcher.SendAsync(
                new ReleaseEscrowCommand(Guid.CreateVersion7(), vendorId, 200_000, "EGP", $"rel-{openStatus}-1", "Day 1 settlement"), ct)).IsSuccess);

            Result<BuildPayoutBatchResponse> day1Batch = await dispatcher.SendAsync(
                new BuildPayoutBatchCommand("EGP", $"payout-batch:day1:{openStatus}:EGP", MinimumThresholdMinorUnits: 10_000), ct);
            Assert.True(day1Batch.IsSuccess);
            Assert.Equal(200_000, day1Batch.Value.Batch.TotalAmountMinorUnits);

            Guid batchId = day1Batch.Value.Batch.Id;
            if (openStatus is "Reviewed" or "Approved" or "Sending")
            {
                Assert.True((await dispatcher.SendAsync(new ReviewPayoutBatchCommand(batchId, reviewer), ct)).IsSuccess);
            }

            if (openStatus is "Approved" or "Sending")
            {
                Assert.True((await dispatcher.SendAsync(new ApprovePayoutBatchCommand(batchId, approver), ct)).IsSuccess);
            }

            if (openStatus == "Sending")
            {
                await using NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct);
                await conn.ExecuteAsync(new CommandDefinition(
                    "UPDATE payments.payout_batches SET status = 'Sending' WHERE id = @Id;",
                    new { Id = batchId },
                    cancellationToken: ct));
            }
        }

        // Day 2 with no new earnings: must NOT double-batch Vendor X.
        fixture.Clock.SetUtcNow(day1.AddDays(1));
        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            Result<BuildPayoutBatchResponse> day2Empty = await dispatcher.SendAsync(
                new BuildPayoutBatchCommand("EGP", $"payout-batch:day2-empty:{openStatus}:EGP", MinimumThresholdMinorUnits: 10_000), ct);
            Assert.True(day2Empty.IsFailure);
            Assert.Equal(PayoutErrors.NoEligibleVendors, day2Empty.Error);

            // Credit +50,000 incremental earnings on Day 2 -> Day 2 batch includes ONLY 50,000 (not 250,000).
            Assert.True((await dispatcher.SendAsync(
                new ReleaseEscrowCommand(Guid.CreateVersion7(), vendorId, 50_000, "EGP", $"rel-{openStatus}-2", "Day 2 settlement"), ct)).IsSuccess);

            Result<BuildPayoutBatchResponse> day2Incremental = await dispatcher.SendAsync(
                new BuildPayoutBatchCommand("EGP", $"payout-batch:day2-inc:{openStatus}:EGP", MinimumThresholdMinorUnits: 10_000), ct);
            Assert.True(day2Incremental.IsSuccess);
            Assert.Equal(50_000, day2Incremental.Value.Batch.TotalAmountMinorUnits);
        }
    }

    [Fact]
    public async Task SendPayouts_RejectsLineExceedingCurrentUnreservedVendorPayableBalance()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid vendorOverdrawn = Guid.CreateVersion7();
        Guid vendorHealthy = Guid.CreateVersion7();
        Guid reviewer = Guid.CreateVersion7();
        Guid approver = Guid.CreateVersion7();
        DateTimeOffset day1 = new(2026, 12, 12, 1, 0, 0, TimeSpan.Zero);

        fixture.Clock.SetUtcNow(day1.AddHours(-80));
        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            Assert.True((await dispatcher.SendAsync(
                new ChangeBankDetailsCommand(vendorOverdrawn, vendorOverdrawn, "Overdrawn Store", "Banque Misr", ValidEgyptIban1, "BMISEGCX", "EGP"), ct)).IsSuccess);
            Assert.True((await dispatcher.SendAsync(
                new ChangeBankDetailsCommand(vendorHealthy, vendorHealthy, "Healthy Store", "CIB", ValidEgyptIban2, "CIBEEGCX", "EGP"), ct)).IsSuccess);
        }

        fixture.Clock.SetUtcNow(day1);
        Guid batchId;
        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            Assert.True((await dispatcher.SendAsync(
                new ReleaseEscrowCommand(Guid.CreateVersion7(), vendorOverdrawn, 200_000, "EGP", "rel-guard-1", "Settled"), ct)).IsSuccess);
            Assert.True((await dispatcher.SendAsync(
                new ReleaseEscrowCommand(Guid.CreateVersion7(), vendorHealthy, 80_000, "EGP", "rel-guard-2", "Settled"), ct)).IsSuccess);

            Result<BuildPayoutBatchResponse> built = await dispatcher.SendAsync(
                new BuildPayoutBatchCommand("EGP", "payout-batch:guard:EGP", MinimumThresholdMinorUnits: 10_000), ct);
            Assert.True(built.IsSuccess);
            batchId = built.Value.Batch.Id;

            Assert.True((await dispatcher.SendAsync(new ReviewPayoutBatchCommand(batchId, reviewer), ct)).IsSuccess);
            Assert.True((await dispatcher.SendAsync(new ApprovePayoutBatchCommand(batchId, approver), ct)).IsSuccess);

            // Post a return reversal debiting vendorOverdrawn by 50,000 AFTER batch build/approve so balance drops to 150,000 < 200,000.
            Assert.True((await dispatcher.SendAsync(
                new PostReturnReversalCommand(
                    Guid.CreateVersion7(),
                    Guid.CreateVersion7(),
                    vendorOverdrawn,
                    RefundMinorUnits: 50_000,
                    CommissionReversalMinorUnits: 0,
                    CurrencyCode: "EGP",
                    IdempotencyKey: "ret-rev-guard-1",
                    Description: "Post-build return debit"), ct)).IsSuccess);

            Result<SendPayoutsResponse> sent = await dispatcher.SendAsync(new SendPayoutsCommand(batchId), ct);
            Assert.True(sent.IsSuccess);
            Assert.Equal(nameof(PayoutBatchStatus.PartiallyFailed), sent.Value.Batch.Status);
            Assert.Equal(1, sent.Value.SentCount);
            Assert.Equal(1, sent.Value.FailedCount);
            Assert.Contains(sent.Value.Batch.Lines, l => l.VendorId == vendorOverdrawn && l.Status == nameof(PayoutLineStatus.Failed));
            Assert.Contains(sent.Value.Batch.Lines, l => l.VendorId == vendorHealthy && l.Status == nameof(PayoutLineStatus.Sent));
        }

        // Gateway should have received ONLY vendorHealthy (never vendorOverdrawn).
        Assert.Single(fixture.BankTransfers.DispatchedBatches);
        Assert.Single(fixture.BankTransfers.DispatchedBatches[0].Lines);
        Assert.Equal(vendorHealthy, fixture.BankTransfers.DispatchedBatches[0].Lines[0].VendorId);
    }
}

public sealed class SendPayoutsBalanceGuardUnitTests
{
    private const string ValidEgyptIban1 = "EG380019000500000000263180002";
    private const string ValidEgyptIban2 = "EG110019000500000000263180003";
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 15, 1, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task SendPayouts_RejectsVendorExceedingUnreservedBalance_WithoutPostingDebitOrDispatching()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        MutableTimeProvider clock = new(BaseNow.AddHours(-80));

        Guid vendorReservedElsewhere = Guid.CreateVersion7();
        Guid vendorSufficient = Guid.CreateVersion7();
        Guid reviewer = Guid.CreateVersion7();
        Guid approver = Guid.CreateVersion7();

        BankAccount bank1 = BankAccount.Register(
            vendorReservedElsewhere, "Store A", "Banque Misr", ValidEgyptIban1, "BMISEGCX",
            Currency.Egp, vendorReservedElsewhere, TimeSpan.FromHours(72), clock).Value;
        BankAccount bank2 = BankAccount.Register(
            vendorSufficient, "Store B", "CIB", ValidEgyptIban2, "CIBEEGCX",
            Currency.Egp, vendorSufficient, TimeSpan.FromHours(72), clock).Value;

        clock.SetUtcNow(BaseNow);
        PayoutBatch batch = PayoutBatch.Build(
            "payout-batch:2026-12-15:EGP",
            Currency.Egp,
            Money.FromMinorUnits(10_000, Currency.Egp).Value,
            [
                new PayoutCandidate(vendorReservedElsewhere, Money.FromMinorUnits(100_000, Currency.Egp).Value, bank1, false),
                new PayoutCandidate(vendorSufficient, Money.FromMinorUnits(60_000, Currency.Egp).Value, bank2, false),
            ],
            clock).Value;
        Assert.True(batch.Review(reviewer, clock).IsSuccess);
        Assert.True(batch.Approve(approver, clock).IsSuccess);

        // Another open Approved batch already reserves 50,000 for vendorReservedElsewhere while ledger balance is 100,000.
        PayoutBatchDto otherOpenBatch = new(
            Guid.CreateVersion7(),
            "payout-batch:2026-12-14:EGP",
            "EGP",
            50_000,
            nameof(PayoutBatchStatus.Approved),
            null,
            BaseNow.AddDays(-1),
            reviewer,
            BaseNow.AddDays(-1),
            approver,
            BaseNow.AddDays(-1),
            null,
            null,
            [
                new PayoutLineDto(
                    Guid.CreateVersion7(),
                    vendorReservedElsewhere,
                    bank1.Id.Value,
                    bank1.GetMaskedIban(),
                    50_000,
                    "EGP",
                    "payout-batch:2026-12-14:EGP:v1",
                    nameof(PayoutLineStatus.Pending),
                    null,
                    null,
                    null,
                    null),
            ]);

        StubBatchRepo batchRepo = new(batch);
        StubBankRepo bankRepo = new(bank1, bank2);
        StubPayoutAccountProvider accountProvider = new();
        StubJournalRepo journalRepo = new();
        StubBankTransferGateway gateway = new();
        StubLedgerReadRepo ledgerRead = new(new Dictionary<Guid, long>
        {
            [vendorReservedElsewhere] = 100_000, // 100k - 50k reserved = 50k < 100k -> reject!
            [vendorSufficient] = 60_000,
        });
        StubBatchReadRepo batchRead = new([otherOpenBatch]);

        SendPayoutsCommandHandler handler = new(
            batchRepo,
            bankRepo,
            accountProvider,
            journalRepo,
            gateway,
            clock,
            NullLogger<SendPayoutsCommandHandler>.Instance,
            ledgerRead,
            batchRead);

        Result<SendPayoutsResponse> res = await handler.HandleAsync(new SendPayoutsCommand(batch.Id.Value), ct);
        Assert.True(res.IsSuccess);
        Assert.Equal(nameof(PayoutBatchStatus.PartiallyFailed), res.Value.Batch.Status);
        Assert.Equal(1, res.Value.SentCount);
        Assert.Equal(1, res.Value.FailedCount);
        Assert.Single(journalRepo.Entries); // ONLY vendorSufficient debited!
        Assert.Single(gateway.DispatchedBatches);
        Assert.Single(gateway.DispatchedBatches[0].Lines);
        Assert.Equal(vendorSufficient, gateway.DispatchedBatches[0].Lines[0].VendorId);
    }

    private sealed class StubBatchRepo(PayoutBatch batch) : IPayoutBatchRepository
    {
        public Task<PayoutBatch?> GetByIdAsync(PayoutBatchId id, CancellationToken cancellationToken) =>
            Task.FromResult<PayoutBatch?>(batch.Id == id ? batch : null);

        public Task<PayoutBatch?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult<PayoutBatch?>(batch.IdempotencyKey == idempotencyKey ? batch : null);

        public Task AddAsync(PayoutBatch b, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class StubBankRepo(params BankAccount[] accounts) : IBankAccountRepository
    {
        private readonly Dictionary<Guid, BankAccount> _map = accounts.ToDictionary(a => a.VendorId);

        public Task<BankAccount?> GetByVendorIdAsync(Guid vendorId, CancellationToken cancellationToken) =>
            Task.FromResult(_map.GetValueOrDefault(vendorId));

        public Task<IReadOnlyDictionary<Guid, BankAccount>> GetByVendorIdsAsync(IReadOnlyCollection<Guid> vendorIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, BankAccount>>(vendorIds.Where(_map.ContainsKey).ToDictionary(id => id, id => _map[id]));

        public Task AddAsync(BankAccount bankAccount, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class StubPayoutAccountProvider : IPayoutLedgerAccountProvider
    {
        private readonly LedgerAccountId _clearing = LedgerAccountId.From(Guid.CreateVersion7());
        private readonly Dictionary<Guid, LedgerAccountId> _payables = [];

        public Task<PayoutLedgerAccounts> GetPayoutAccountsAsync(Guid vendorId, Currency currency, CancellationToken cancellationToken)
        {
            if (!_payables.TryGetValue(vendorId, out LedgerAccountId? id))
            {
                id = LedgerAccountId.From(Guid.CreateVersion7());
                _payables[vendorId] = id;
            }

            return Task.FromResult(new PayoutLedgerAccounts(id, _clearing));
        }
    }

    private sealed class StubJournalRepo : IJournalEntryRepository
    {
        public List<JournalEntry> Entries { get; } = [];

        public Task<JournalEntry?> GetByIdAsync(JournalEntryId id, CancellationToken cancellationToken) =>
            Task.FromResult(Entries.FirstOrDefault(e => e.Id == id));

        public Task<JournalEntry?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(Entries.FirstOrDefault(e => e.IdempotencyKey == idempotencyKey));

        public Task<bool> ExistsReversalForAsync(JournalEntryId originalEntryId, CancellationToken cancellationToken) =>
            Task.FromResult(Entries.Any(e => e.ReversedEntryId == originalEntryId));

        public Task AddAsync(JournalEntry entry, CancellationToken cancellationToken)
        {
            Entries.Add(entry);
            return Task.CompletedTask;
        }
    }

    private sealed class StubLedgerReadRepo(Dictionary<Guid, long> balances) : ILedgerReadRepository
    {
        public Task<VendorBalanceDto?> GetVendorBalanceAsync(Guid vendorId, string currencyCode, DateTimeOffset asOfUtc, CancellationToken cancellationToken) =>
            Task.FromResult<VendorBalanceDto?>(balances.TryGetValue(vendorId, out long amt)
                ? new VendorBalanceDto(vendorId, currencyCode, amt, 0L, asOfUtc)
                : null);

        public Task<AccountStatementDto?> GetAccountStatementAsync(Guid ledgerAccountId, DateTimeOffset? fromUtc, DateTimeOffset? toUtc, int limit, DateTimeOffset? cursorPostedAt, Guid? cursorLineId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<TrialBalanceDto> GetTrialBalanceAsync(DateTimeOffset asOfUtc, string currencyCode, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class StubBatchReadRepo(IReadOnlyList<PayoutBatchDto> batches) : IPayoutBatchReadRepository
    {
        public Task<IReadOnlyList<PayoutBatchDto>> ListBatchesAsync(string? status, CancellationToken cancellationToken) =>
            Task.FromResult(batches);

        public Task<PayoutBatchDto?> GetBatchByIdAsync(Guid batchId, CancellationToken cancellationToken) =>
            Task.FromResult(batches.FirstOrDefault(b => b.Id == batchId));
    }
}
