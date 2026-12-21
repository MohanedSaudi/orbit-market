using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Application.IntegrationEventHandlers;
using Orbit.Modules.Payments.Application.Ledger;
using Orbit.Modules.Payments.Application.Ledger.PostAdTopUp;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.Ledger.Events;
using Orbit.Modules.Payments.Infrastructure.Messaging;
using Orbit.Modules.Payments.IntegrationTests.Fixtures;

namespace Orbit.Modules.Payments.IntegrationTests.IntegrationEventHandlers;

public sealed class AdsLedgerHandlersTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task PostAdTopUp_CreditsAdWalletLiabilityMapsAdTopUpPaidEventAndIsIdempotent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Harness h = new();
        Guid topUpId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid paymentIntentId = Guid.CreateVersion7();

        PostAdTopUpCommand cmd = new(topUpId, storeId, paymentIntentId, 25_000, "EGP", $"ad-topup:{topUpId:N}", "Vendor ad wallet top-up");
        Result<Guid> first = await h.TopUpHandler.HandleAsync(cmd, ct);
        Result<Guid> replay = await h.TopUpHandler.HandleAsync(cmd, ct);

        Assert.True(first.IsSuccess);
        Assert.True(replay.IsSuccess);
        Assert.Equal(first.Value, replay.Value);

        JournalEntry entry = Assert.Single(h.Journals.Entries);
        LedgerAccountId walletId = h.Accounts.GetWalletAccountId(storeId);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == h.Accounts.PlatformCashId && l.Debit.MinorUnits == 25_000);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == walletId && l.Credit.MinorUnits == 25_000);

        AdTopUpPaidDomainEvent domainEvent = Assert.Single(entry.DomainEvents.OfType<AdTopUpPaidDomainEvent>());
        PaymentsOutboxEventMapper mapper = new();
        OutboxEventDescriptor? descriptor = mapper.Map(domainEvent);
        Assert.NotNull(descriptor);
        Assert.Equal(PaymentsEventTypes.AdTopUpPaid, descriptor.EventType);

        AdTopUpPaidIntegrationEvent integrationEvent = Assert.IsType<AdTopUpPaidIntegrationEvent>(descriptor.Payload);
        Assert.Equal(topUpId, integrationEvent.TopUpId);
        Assert.Equal(storeId, integrationEvent.StoreId);
        Assert.Equal(25_000, integrationEvent.AmountMinorUnits);
        Assert.Equal("EGP", integrationEvent.CurrencyCode);
        Assert.Equal(paymentIntentId, integrationEvent.PaymentIntentId);
    }

    [Fact]
    public async Task OnPlacementBooked_PostsBalancedLiabilityToRevenueEntryAndReplaysIdempotently()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Harness h = new();
        Guid bookingId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        PlacementBookedIntegrationEvent ev = new(
            Guid.CreateVersion7(), BaseNow, bookingId, Guid.CreateVersion7(), storeId, BaseNow, BaseNow.AddDays(7), 15_000, "EGP");

        await h.PlacementHandler.HandleAsync(CreateContext(ev, AdsEventTypes.PlacementBooked, bookingId), ct);
        await h.PlacementHandler.HandleAsync(CreateContext(ev, AdsEventTypes.PlacementBooked, bookingId), ct);

        JournalEntry entry = Assert.Single(h.Journals.Entries);
        Assert.Equal("PlacementBooked", entry.ReferenceType);
        Assert.Equal(15_000, entry.TotalDebits.MinorUnits);
        Assert.Equal(15_000, entry.TotalCredits.MinorUnits);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == h.Accounts.GetWalletAccountId(storeId) && l.Debit.MinorUnits == 15_000);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == h.Accounts.AdRevenueId && l.Credit.MinorUnits == 15_000);
    }

    [Fact]
    public async Task OnAdSpendSettled_PostsBalancedLiabilityToRevenueEntryAndReplaysIdempotently()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Harness h = new();
        Guid batchId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        AdSpendSettledIntegrationEvent ev = new(
            Guid.CreateVersion7(), BaseNow, batchId, Guid.CreateVersion7(), storeId, 42, 8_400, "EGP", BaseNow.AddHours(-1), BaseNow);

        await h.SpendHandler.HandleAsync(CreateContext(ev, AdsEventTypes.AdSpendSettled, batchId), ct);
        await h.SpendHandler.HandleAsync(CreateContext(ev, AdsEventTypes.AdSpendSettled, batchId), ct);

        JournalEntry entry = Assert.Single(h.Journals.Entries);
        Assert.Equal("AdSpendSettled", entry.ReferenceType);
        Assert.Equal(8_400, entry.TotalDebits.MinorUnits);
        Assert.Equal(8_400, entry.TotalCredits.MinorUnits);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == h.Accounts.GetWalletAccountId(storeId) && l.Debit.MinorUnits == 8_400);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == h.Accounts.AdRevenueId && l.Credit.MinorUnits == 8_400);
    }

    [Fact]
    public async Task Consumers_WhenPayloadInvalid_ThrowNonRetryableIntegrationEventException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Harness h = new();

        PlacementBookedIntegrationEvent badPlacement = new(
            Guid.CreateVersion7(), BaseNow, Guid.Empty, Guid.CreateVersion7(), Guid.CreateVersion7(), BaseNow, BaseNow.AddDays(1), 100, "EGP");
        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            h.PlacementHandler.HandleAsync(CreateContext(badPlacement, AdsEventTypes.PlacementBooked, Guid.NewGuid()), ct));

        AdSpendSettledIntegrationEvent badSpend = new(
            Guid.CreateVersion7(), BaseNow, Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), -1, 0, "ZZZ", BaseNow.AddHours(-1), BaseNow);
        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            h.SpendHandler.HandleAsync(CreateContext(badSpend, AdsEventTypes.AdSpendSettled, badSpend.SettlementBatchId), ct));

        Assert.Empty(h.Journals.Entries);
    }

    private static ConsumeContext<T> CreateContext<T>(T message, string eventType, Guid aggregateId)
        where T : class =>
        new(message, Guid.CreateVersion7(), eventType, 1, BaseNow, aggregateId.ToString("D"), 1, null, null, null, 1, 0);

    private sealed class Harness
    {
        public Harness()
        {
            MutableTimeProvider clock = new(BaseNow);
            Journals = new InMemoryJournalEntryRepository();
            Accounts = new FakeAdAccountProvider();
            TopUpHandler = new PostAdTopUpCommandHandler(Accounts, Journals, clock, NullLogger<PostAdTopUpCommandHandler>.Instance);
            PlacementHandler = new OnPlacementBookedHandler(Accounts, Journals, clock, NullLogger<OnPlacementBookedHandler>.Instance);
            SpendHandler = new OnAdSpendSettledHandler(Accounts, Journals, clock, NullLogger<OnAdSpendSettledHandler>.Instance);
        }

        public InMemoryJournalEntryRepository Journals { get; }
        public FakeAdAccountProvider Accounts { get; }
        public PostAdTopUpCommandHandler TopUpHandler { get; }
        public OnPlacementBookedHandler PlacementHandler { get; }
        public OnAdSpendSettledHandler SpendHandler { get; }
    }

    private sealed class InMemoryJournalEntryRepository : IJournalEntryRepository
    {
        public List<JournalEntry> Entries { get; } = [];
        public Task<JournalEntry?> GetByIdAsync(JournalEntryId id, CancellationToken ct) => Task.FromResult(Entries.FirstOrDefault(x => x.Id == id));
        public Task<JournalEntry?> GetByIdempotencyKeyAsync(string key, CancellationToken ct) => Task.FromResult(Entries.FirstOrDefault(x => x.IdempotencyKey == key));
        public Task<bool> ExistsReversalForAsync(JournalEntryId id, CancellationToken ct) => Task.FromResult(Entries.Any(x => x.ReversedEntryId == id));
        public Task AddAsync(JournalEntry entry, CancellationToken ct)
        {
            Entries.Add(entry);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAdAccountProvider : IAdLedgerAccountProvider
    {
        private readonly Dictionary<Guid, LedgerAccountId> _wallets = [];
        public LedgerAccountId PlatformCashId { get; } = LedgerAccountId.From(Guid.CreateVersion7());
        public LedgerAccountId AdRevenueId { get; } = LedgerAccountId.From(Guid.CreateVersion7());

        public LedgerAccountId GetWalletAccountId(Guid storeId)
        {
            if (!_wallets.TryGetValue(storeId, out LedgerAccountId? id))
            {
                id = LedgerAccountId.From(Guid.CreateVersion7());
                _wallets[storeId] = id;
            }

            return id;
        }

        public Task<AdLedgerAccounts> GetAdAccountsAsync(Guid storeId, Currency currency, CancellationToken ct) =>
            Task.FromResult(new AdLedgerAccounts(PlatformCashId, GetWalletAccountId(storeId), AdRevenueId));
    }
}
