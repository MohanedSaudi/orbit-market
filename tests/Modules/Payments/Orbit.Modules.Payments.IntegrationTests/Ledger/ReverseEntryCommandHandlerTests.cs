using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.Ledger;
using Orbit.Modules.Payments.Application.Ledger.ReverseEntry;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.Ledger.Events;
using Orbit.Modules.Payments.IntegrationTests.Fixtures;

namespace Orbit.Modules.Payments.IntegrationTests.Ledger;

public sealed class ReverseEntryCommandHandlerTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ReverseEntry_CreatesBalancedMirrorReversalAndIsIdempotent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Harness h = new();
        JournalEntry original = JournalEntry.Post(
            "CommissionCharge",
            Guid.CreateVersion7().ToString("D"),
            "commission:orig-1",
            "Commission charge",
            [
                JournalLineInput.Debit(h.Accounts.EscrowId, Money.FromMinorUnits(2_250, Currency.Egp).Value, "Escrow debited"),
                JournalLineInput.Credit(h.Accounts.CommissionRevenueId, Money.FromMinorUnits(2_250, Currency.Egp).Value, "Commission credited"),
            ],
            h.Clock).Value;
        await h.Journals.AddAsync(original, ct);

        h.Clock.Advance(TimeSpan.FromMinutes(5));
        ReverseEntryCommand cmd = new(original.Id.Value, "rev:orig-1", "Full commission reversal");

        Result<Guid> first = await h.ReverseHandler.HandleAsync(cmd, ct);
        Result<Guid> replay = await h.ReverseHandler.HandleAsync(cmd, ct);

        Assert.True(first.IsSuccess);
        Assert.True(replay.IsSuccess);
        Assert.Equal(first.Value, replay.Value);
        Assert.Equal(2, h.Journals.Entries.Count);

        JournalEntry reversal = h.Journals.Entries[1];
        Assert.Equal(original.Id, reversal.ReversedEntryId);
        Assert.Equal(2_250, reversal.TotalDebits.MinorUnits);
        Assert.Equal(2_250, reversal.TotalCredits.MinorUnits);
        Assert.Contains(reversal.Lines, l => l.LedgerAccountId == h.Accounts.EscrowId && l.Credit.MinorUnits == 2_250);
        Assert.Contains(reversal.Lines, l => l.LedgerAccountId == h.Accounts.CommissionRevenueId && l.Debit.MinorUnits == 2_250);

        LedgerReversalPostedDomainEvent ev = Assert.Single(reversal.DomainEvents.OfType<LedgerReversalPostedDomainEvent>());
        Assert.Equal(original.Id, ev.ReversedEntryId);
        Assert.Equal(reversal.Id, ev.ReversalEntryId);
    }

    [Fact]
    public async Task ReverseEntry_RejectsMissingEntryDoubleReversalAndReversingAReversal()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Harness h = new();

        Result<Guid> missing = await h.ReverseHandler.HandleAsync(
            new ReverseEntryCommand(Guid.CreateVersion7(), "rev:missing", "Missing"),
            ct);
        Assert.True(missing.IsFailure);
        Assert.Equal(ErrorType.NotFound, missing.Error.Type);

        JournalEntry original = JournalEntry.Post(
            "EscrowRelease",
            Guid.CreateVersion7().ToString("D"),
            "escrow:orig-2",
            "Release",
            [
                JournalLineInput.Debit(h.Accounts.EscrowId, Money.FromMinorUnits(20_250, Currency.Egp).Value),
                JournalLineInput.Credit(h.Accounts.GetVendorAccountId(Guid.CreateVersion7()), Money.FromMinorUnits(20_250, Currency.Egp).Value),
            ],
            h.Clock).Value;
        await h.Journals.AddAsync(original, ct);

        Result<Guid> first = await h.ReverseHandler.HandleAsync(
            new ReverseEntryCommand(original.Id.Value, "rev:orig-2a", "First reversal"),
            ct);
        Assert.True(first.IsSuccess);

        // Second reversal with a different idempotency key is rejected as conflict.
        Result<Guid> duplicate = await h.ReverseHandler.HandleAsync(
            new ReverseEntryCommand(original.Id.Value, "rev:orig-2b", "Second reversal"),
            ct);
        Assert.True(duplicate.IsFailure);
        Assert.Equal(ErrorType.Conflict, duplicate.Error.Type);

        // Reversing the reversal entry itself is rejected by aggregate invariant.
        Result<Guid> reverseOfReversal = await h.ReverseHandler.HandleAsync(
            new ReverseEntryCommand(first.Value, "rev:of-rev", "Reverse reversal"),
            ct);
        Assert.True(reverseOfReversal.IsFailure);
        Assert.Equal(LedgerErrors.CannotReverseReversal, reverseOfReversal.Error);
    }

    [Fact]
    public async Task PostReturnReversal_PostsBalancedCommissionAndVendorDebitLinesAndIsIdempotent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Harness h = new();
        Guid returnId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();

        PostReturnReversalCommand cmd = new(
            returnId,
            subOrderId,
            vendorId,
            RefundMinorUnits: 22_500,
            CommissionReversalMinorUnits: 2_250,
            CurrencyCode: "EGP",
            IdempotencyKey: $"return-reversal:{returnId:N}",
            Description: "Proportional return reversal");

        Result<Guid> first = await h.ReturnReversalHandler.HandleAsync(cmd, ct);
        Result<Guid> replay = await h.ReturnReversalHandler.HandleAsync(cmd, ct);

        Assert.True(first.IsSuccess);
        Assert.True(replay.IsSuccess);
        Assert.Equal(first.Value, replay.Value);

        JournalEntry entry = Assert.Single(h.Journals.Entries);
        Assert.Equal("ReturnReversal", entry.ReferenceType);
        Assert.Equal(returnId.ToString("D"), entry.ReferenceId);
        Assert.Equal(22_500, entry.TotalDebits.MinorUnits);
        Assert.Equal(22_500, entry.TotalCredits.MinorUnits);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == h.Accounts.CommissionRevenueId && l.Debit.MinorUnits == 2_250);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == h.Accounts.GetVendorAccountId(vendorId) && l.Debit.MinorUnits == 20_250);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == h.Accounts.PlatformCashId && l.Credit.MinorUnits == 22_500);
    }

    [Fact]
    public async Task PostReturnReversal_WhenZeroCommission_PostsTwoLineVendorDebitAndPlatformCashCredit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Harness h = new();
        Guid returnId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();

        Result<Guid> result = await h.ReturnReversalHandler.HandleAsync(
            new PostReturnReversalCommand(
                returnId,
                subOrderId,
                vendorId,
                RefundMinorUnits: 10_000,
                CommissionReversalMinorUnits: 0,
                CurrencyCode: "EGP",
                IdempotencyKey: $"return-reversal:{returnId:N}",
                Description: "Zero-commission return reversal"),
            ct);

        Assert.True(result.IsSuccess);
        JournalEntry entry = Assert.Single(h.Journals.Entries);
        Assert.Equal(2, entry.Lines.Count);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == h.Accounts.GetVendorAccountId(vendorId) && l.Debit.MinorUnits == 10_000);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == h.Accounts.PlatformCashId && l.Credit.MinorUnits == 10_000);
    }

    private sealed class Harness
    {
        public Harness()
        {
            Clock = new MutableTimeProvider(BaseNow);
            Journals = new InMemoryJournalEntryRepository();
            Accounts = new FakeLedgerAccounts();
            ReverseHandler = new ReverseEntryCommandHandler(
                Journals,
                Clock,
                NullLogger<ReverseEntryCommandHandler>.Instance);
            ReturnReversalHandler = new PostReturnReversalCommandHandler(
                Accounts,
                Accounts,
                Journals,
                Clock,
                NullLogger<PostReturnReversalCommandHandler>.Instance);
        }

        public MutableTimeProvider Clock { get; }

        public InMemoryJournalEntryRepository Journals { get; }

        public FakeLedgerAccounts Accounts { get; }

        public ReverseEntryCommandHandler ReverseHandler { get; }

        public PostReturnReversalCommandHandler ReturnReversalHandler { get; }
    }

    private sealed class InMemoryJournalEntryRepository : IJournalEntryRepository
    {
        public List<JournalEntry> Entries { get; } = [];

        public Task<JournalEntry?> GetByIdAsync(JournalEntryId id, CancellationToken cancellationToken) =>
            Task.FromResult(Entries.FirstOrDefault(x => x.Id == id));

        public Task<JournalEntry?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(Entries.FirstOrDefault(x => string.Equals(x.IdempotencyKey, idempotencyKey, StringComparison.Ordinal)));

        public Task<bool> ExistsReversalForAsync(JournalEntryId originalEntryId, CancellationToken cancellationToken) =>
            Task.FromResult(Entries.Any(x => x.ReversedEntryId == originalEntryId));

        public Task AddAsync(JournalEntry entry, CancellationToken cancellationToken)
        {
            Entries.Add(entry);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeLedgerAccounts : IPlatformLedgerAccountProvider, ISettlementLedgerAccountProvider
    {
        private readonly Dictionary<Guid, LedgerAccountId> _vendorAccounts = [];

        public LedgerAccountId PlatformCashId { get; } = LedgerAccountId.From(Guid.CreateVersion7());

        public LedgerAccountId EscrowId { get; } = LedgerAccountId.From(Guid.CreateVersion7());

        public LedgerAccountId CommissionRevenueId { get; } = LedgerAccountId.From(Guid.CreateVersion7());

        public LedgerAccountId GetVendorAccountId(Guid vendorId)
        {
            if (!_vendorAccounts.TryGetValue(vendorId, out LedgerAccountId? id))
            {
                id = LedgerAccountId.From(Guid.CreateVersion7());
                _vendorAccounts[vendorId] = id;
            }

            return id;
        }

        public Task<PlatformLedgerAccounts> GetCaptureAndRefundAccountsAsync(Currency currency, CancellationToken cancellationToken) =>
            Task.FromResult(new PlatformLedgerAccounts(PlatformCashId, EscrowId));

        public Task<SettlementLedgerAccounts> GetSettlementAccountsAsync(Guid vendorId, Currency currency, CancellationToken cancellationToken) =>
            Task.FromResult(new SettlementLedgerAccounts(EscrowId, CommissionRevenueId, GetVendorAccountId(vendorId)));
    }
}
