using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Application.IntegrationEventHandlers;
using Orbit.Modules.Payments.Application.Ledger;
using Orbit.Modules.Payments.Application.Ledger.ChargeCommission;
using Orbit.Modules.Payments.Application.Ledger.ReleaseEscrow;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.Ledger.Events;
using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.IntegrationTests.Fixtures;

namespace Orbit.Modules.Payments.IntegrationTests.IntegrationEventHandlers;

public sealed class OnReturnWindowClosedHandlerTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task HandleAsync_PostsCommissionOnNetGoodsExclShippingAndReleasesNetVendorPayable()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();

        // Net goods = 100.00 EGP (10_000 piastres), shipping = 50.00 EGP (5_000 piastres), total = 150.00 EGP (15_000).
        // Frozen R1 rate = 10% on net goods only -> commission = 1_000, vendor payable = 14_000.
        SeedCapturedIntent(h, orderGroupId, buyerId, 15_000, Currency.Egp);
        h.Ordering.SeedSubOrder(
            subOrderId,
            orderGroupId,
            buyerId,
            storeId,
            subtotalMinorUnits: 10_000,
            shippingFeeMinorUnits: 5_000,
            currencyCode: "EGP",
            lines: [CreateLine(netMinorUnits: 10_000, commissionRate: 0.10m, currencyCode: "EGP")]);

        await h.Handler.HandleAsync(CreateContext(CreateEvent(subOrderId, orderGroupId, storeId, 15_000, "EGP")), ct);

        Assert.Equal(2, h.Journals.Entries.Count);

        JournalEntry commissionEntry = Assert.Single(h.Journals.Entries, e => e.ReferenceType == "CommissionCharge");
        Assert.Contains(commissionEntry.Lines, l => l.LedgerAccountId == h.Accounts.EscrowId && l.Debit.MinorUnits == 1_000);
        Assert.Contains(commissionEntry.Lines, l => l.LedgerAccountId == h.Accounts.CommissionRevenueId && l.Credit.MinorUnits == 1_000);
        CommissionChargedDomainEvent commissionEvent = Assert.Single(commissionEntry.DomainEvents.OfType<CommissionChargedDomainEvent>());
        Assert.Equal(1_000, commissionEvent.CommissionAmount.MinorUnits);
        Assert.Equal(storeId, commissionEvent.VendorId);

        JournalEntry releaseEntry = Assert.Single(h.Journals.Entries, e => e.ReferenceType == "EscrowRelease");
        LedgerAccountId vendorPayableId = h.Accounts.GetVendorAccountId(storeId);
        Assert.Contains(releaseEntry.Lines, l => l.LedgerAccountId == h.Accounts.EscrowId && l.Debit.MinorUnits == 14_000);
        Assert.Contains(releaseEntry.Lines, l => l.LedgerAccountId == vendorPayableId && l.Credit.MinorUnits == 14_000);

        EscrowReleasedDomainEvent releasedEvent = Assert.Single(releaseEntry.DomainEvents.OfType<EscrowReleasedDomainEvent>());
        Assert.Equal(14_000, releasedEvent.Amount.MinorUnits);
        VendorBalanceCreditedDomainEvent creditedEvent = Assert.Single(releaseEntry.DomainEvents.OfType<VendorBalanceCreditedDomainEvent>());
        Assert.Equal(14_000, creditedEvent.Amount.MinorUnits);
        Assert.Equal(storeId, creditedEvent.VendorId);
    }

    [Fact]
    public async Task HandleAsync_AppliesExactBankersRoundingAcrossMultiLineAndThreeDecimalCurrency()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();

        // KWD (3 decimals, fils): two active lines of 105 fils + 105 fils = 210 fils net, plus 1 cancelled line of 500 fils.
        // Shipping = 250 fils, total = 460 fils.
        // At 10% frozen rate: exact sum = 21.0 -> 21 fils commission (zero multi-line drift), vendor payable = 439 fils.
        SeedCapturedIntent(h, orderGroupId, buyerId, 460, Currency.Kwd);
        h.Ordering.SeedSubOrder(
            subOrderId,
            orderGroupId,
            buyerId,
            storeId,
            subtotalMinorUnits: 210,
            shippingFeeMinorUnits: 250,
            currencyCode: "KWD",
            lines:
            [
                CreateLine(netMinorUnits: 105, commissionRate: 0.10m, currencyCode: "KWD"),
                CreateLine(netMinorUnits: 105, commissionRate: 0.10m, currencyCode: "KWD"),
                CreateLine(netMinorUnits: 500, commissionRate: 0.10m, currencyCode: "KWD", isCancelled: true),
            ]);

        await h.Handler.HandleAsync(CreateContext(CreateEvent(subOrderId, orderGroupId, storeId, 460, "KWD")), ct);

        JournalEntry commission = Assert.Single(h.Journals.Entries, e => e.ReferenceType == "CommissionCharge");
        JournalEntry release = Assert.Single(h.Journals.Entries, e => e.ReferenceType == "EscrowRelease");
        Assert.Equal(21, commission.TotalDebits.MinorUnits);
        Assert.Equal(Currency.Kwd, commission.Currency);
        Assert.Equal(439, release.TotalDebits.MinorUnits);
        Assert.Equal(Currency.Kwd, release.Currency);
    }

    [Fact]
    public void Calculator_BankersRoundingMidpointTiesRoundToEven()
    {
        Guid subOrderId = Guid.CreateVersion7();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();

        // 105 * 0.10 = 10.5 -> banker's rounds to even = 10.
        SubOrderSummaryDto evenDown = BuildSummary(subOrderId, orderGroupId, storeId, 105, 0, "EGP",
            [CreateLine(105, 0.10m, "EGP")]);
        Result<EscrowSettlementBreakdown> r1 = EscrowSettlementCalculator.Calculate(evenDown, Currency.Egp);
        Assert.True(r1.IsSuccess);
        Assert.Equal(10, r1.Value.Commission.MinorUnits);
        Assert.Equal(95, r1.Value.VendorNet.MinorUnits);

        // 115 * 0.10 = 11.5 -> banker's rounds to even = 12.
        SubOrderSummaryDto evenUp = BuildSummary(subOrderId, orderGroupId, storeId, 115, 0, "EGP",
            [CreateLine(115, 0.10m, "EGP")]);
        Result<EscrowSettlementBreakdown> r2 = EscrowSettlementCalculator.Calculate(evenUp, Currency.Egp);
        Assert.True(r2.IsSuccess);
        Assert.Equal(12, r2.Value.Commission.MinorUnits);
        Assert.Equal(103, r2.Value.VendorNet.MinorUnits);
    }

    [Fact]
    public async Task HandleAsync_WhenCommissionRateIsZero_SkipsCommissionEntryAndReleasesFullEscrow()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();

        SeedCapturedIntent(h, orderGroupId, buyerId, 8_000, Currency.Egp);
        h.Ordering.SeedSubOrder(
            subOrderId,
            orderGroupId,
            buyerId,
            storeId,
            subtotalMinorUnits: 8_000,
            shippingFeeMinorUnits: 0,
            currencyCode: "EGP",
            lines: [CreateLine(netMinorUnits: 8_000, commissionRate: 0m, currencyCode: "EGP")]);

        await h.Handler.HandleAsync(CreateContext(CreateEvent(subOrderId, orderGroupId, storeId, 8_000, "EGP")), ct);

        JournalEntry release = Assert.Single(h.Journals.Entries);
        Assert.Equal("EscrowRelease", release.ReferenceType);
        Assert.Equal(8_000, release.TotalCredits.MinorUnits);
    }

    [Fact]
    public async Task HandleAsync_WhenReplayedIdempotently_DoesNotDuplicateJournalEntries()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();

        SeedCapturedIntent(h, orderGroupId, buyerId, 10_000, Currency.Egp);
        h.Ordering.SeedSubOrder(
            subOrderId,
            orderGroupId,
            buyerId,
            storeId,
            subtotalMinorUnits: 10_000,
            shippingFeeMinorUnits: 0,
            currencyCode: "EGP",
            lines: [CreateLine(netMinorUnits: 10_000, commissionRate: 0.10m, currencyCode: "EGP")]);

        ReturnWindowClosedIntegrationEvent ev = CreateEvent(subOrderId, orderGroupId, storeId, 10_000, "EGP");
        await h.Handler.HandleAsync(CreateContext(ev), ct);
        await h.Handler.HandleAsync(CreateContext(ev), ct);

        Assert.Equal(2, h.Journals.Entries.Count);
    }

    [Fact]
    public async Task HandleAsync_WhenIntentNotYetCaptured_ThrowsRetryableInvalidOperationException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();

        PaymentIntent intent = PaymentIntent.Create(
            orderGroupId,
            buyerId,
            Money.FromMinorUnits(10_000, Currency.Egp).Value,
            PaymentMethod.Card,
            CaptureMode.AuthThenCapture,
            $"idem-{orderGroupId:N}",
            h.Clock).Value;
        Assert.True(intent.Authorize(ProviderReference.Create("paymob", "tx-auth-only").Value, h.Clock).IsSuccess);
        h.Intents.Seed(intent);
        h.Ordering.SeedSubOrder(
            subOrderId,
            orderGroupId,
            buyerId,
            storeId,
            subtotalMinorUnits: 10_000,
            shippingFeeMinorUnits: 0,
            currencyCode: "EGP",
            lines: [CreateLine(netMinorUnits: 10_000, commissionRate: 0.10m, currencyCode: "EGP")]);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            h.Handler.HandleAsync(CreateContext(CreateEvent(subOrderId, orderGroupId, storeId, 10_000, "EGP")), ct));

        Assert.Empty(h.Journals.Entries);
    }

    [Fact]
    public async Task HandleAsync_WhenPayloadInvalidOrMissingSubOrder_ThrowsNonRetryableException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();

        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            h.Handler.HandleAsync(CreateContext(CreateEvent(Guid.Empty, Guid.CreateVersion7(), Guid.CreateVersion7(), 100, "EGP")), ct));

        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            h.Handler.HandleAsync(CreateContext(CreateEvent(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), 100, "EGP")), ct));
    }

    private static void SeedCapturedIntent(Harness h, Guid orderGroupId, Guid buyerId, long totalMinorUnits, Currency currency)
    {
        Money money = Money.FromMinorUnits(totalMinorUnits, currency).Value;
        PaymentIntent intent = PaymentIntent.Create(
            orderGroupId,
            buyerId,
            money,
            PaymentMethod.Meeza,
            CaptureMode.CaptureAtCheckout,
            $"idem-{orderGroupId:N}",
            h.Clock).Value;
        Assert.True(intent.Capture(money, ProviderReference.Create("paymob", $"tx-{orderGroupId:N}").Value, h.Clock).IsSuccess);
        h.Intents.Seed(intent);
    }

    private static OrderLineDto CreateLine(long netMinorUnits, decimal commissionRate, string currencyCode, bool isCancelled = false) =>
        new(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "SKU-TEST",
            1,
            isCancelled,
            new OrderLinePriceSnapshotDto(
                netMinorUnits,
                netMinorUnits,
                0,
                netMinorUnits,
                0.14m,
                0,
                commissionRate,
                currencyCode,
                BaseNow));

    private static SubOrderSummaryDto BuildSummary(
        Guid subOrderId,
        Guid orderGroupId,
        Guid storeId,
        long subtotalMinorUnits,
        long shippingFeeMinorUnits,
        string currencyCode,
        IReadOnlyList<OrderLineDto> lines) =>
        new(
            subOrderId,
            orderGroupId,
            Guid.CreateVersion7(),
            storeId,
            "Completed",
            subtotalMinorUnits,
            shippingFeeMinorUnits,
            subtotalMinorUnits + shippingFeeMinorUnits,
            currencyCode,
            new OrderAddressDto("Mona", "+201001234567", "14 Maadi St", null, "Cairo", "EG-C", "11728", "EG"),
            BaseNow,
            BaseNow,
            lines);

    private static ReturnWindowClosedIntegrationEvent CreateEvent(
        Guid subOrderId,
        Guid orderGroupId,
        Guid storeId,
        long totalMinorUnits,
        string currencyCode) =>
        new(
            EventId: Guid.CreateVersion7(),
            OccurredAt: BaseNow,
            SubOrderId: subOrderId,
            OrderGroupId: orderGroupId,
            StoreId: storeId,
            TotalMinorUnits: totalMinorUnits,
            CurrencyCode: currencyCode);

    private static ConsumeContext<ReturnWindowClosedIntegrationEvent> CreateContext(ReturnWindowClosedIntegrationEvent message) =>
        new(
            Message: message,
            EventId: message.EventId,
            EventType: OrderingEventTypes.ReturnWindowClosed,
            Version: 1,
            OccurredAt: message.OccurredAt,
            AggregateId: message.SubOrderId.ToString("D"),
            AggregateVersion: 1,
            CorrelationId: null,
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);

    private sealed class Harness : IDisposable
    {
        public Harness()
        {
            Clock = new MutableTimeProvider(BaseNow);
            Intents = new InMemoryPaymentIntentRepository();
            Journals = new InMemoryJournalEntryRepository();
            Accounts = new FakeSettlementAccountProvider();
            Ordering = new FakeOrderingApi();
            ChargeCommissionHandler = new ChargeCommissionCommandHandler(
                Accounts,
                Journals,
                Clock,
                NullLogger<ChargeCommissionCommandHandler>.Instance);
            ReleaseEscrowHandler = new ReleaseEscrowCommandHandler(
                Accounts,
                Journals,
                Clock,
                NullLogger<ReleaseEscrowCommandHandler>.Instance);
            Handler = new OnReturnWindowClosedHandler(
                Ordering,
                Intents,
                ChargeCommissionHandler,
                ReleaseEscrowHandler,
                NullLogger<OnReturnWindowClosedHandler>.Instance);
        }

        public MutableTimeProvider Clock { get; }

        public InMemoryPaymentIntentRepository Intents { get; }

        public InMemoryJournalEntryRepository Journals { get; }

        public FakeSettlementAccountProvider Accounts { get; }

        public FakeOrderingApi Ordering { get; }

        public ChargeCommissionCommandHandler ChargeCommissionHandler { get; }

        public ReleaseEscrowCommandHandler ReleaseEscrowHandler { get; }

        public OnReturnWindowClosedHandler Handler { get; }

        public void Dispose()
        {
        }
    }

    private sealed class FakeOrderingApi : IOrderingApi
    {
        private readonly Dictionary<Guid, SubOrderSummaryDto> _subOrders = [];

        public void SeedSubOrder(
            Guid subOrderId,
            Guid orderGroupId,
            Guid buyerId,
            Guid storeId,
            long subtotalMinorUnits,
            long shippingFeeMinorUnits,
            string currencyCode,
            IReadOnlyList<OrderLineDto> lines)
        {
            _subOrders[subOrderId] = new SubOrderSummaryDto(
                subOrderId,
                orderGroupId,
                buyerId,
                storeId,
                "Completed",
                subtotalMinorUnits,
                shippingFeeMinorUnits,
                subtotalMinorUnits + shippingFeeMinorUnits,
                currencyCode,
                new OrderAddressDto("Mona", "+201001234567", "14 Maadi St", null, "Cairo", "EG-C", "11728", "EG"),
                BaseNow,
                BaseNow,
                lines);
        }

        public Task<SubOrderSummaryDto?> GetSubOrderSummaryAsync(Guid subOrderId, CancellationToken cancellationToken) =>
            Task.FromResult(_subOrders.GetValueOrDefault(subOrderId));

        public Task<bool> HasBuyerDeliveredSkuAsync(Guid buyerId, Guid skuId, CancellationToken cancellationToken) =>
            Task.FromResult(false);
    }

    private sealed class InMemoryPaymentIntentRepository : IPaymentIntentRepository
    {
        private readonly Dictionary<PaymentIntentId, PaymentIntent> _byId = [];

        public void Seed(PaymentIntent intent) => _byId[intent.Id] = intent;

        public Task<PaymentIntent?> GetByIdAsync(PaymentIntentId id, CancellationToken cancellationToken) =>
            Task.FromResult(_byId.GetValueOrDefault(id));

        public Task<PaymentIntent?> GetByOrderGroupIdAsync(Guid orderGroupId, CancellationToken cancellationToken) =>
            Task.FromResult(_byId.Values.FirstOrDefault(x => x.OrderGroupId == orderGroupId));

        public Task<PaymentIntent?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(_byId.Values.FirstOrDefault(x => string.Equals(x.IdempotencyKey, idempotencyKey, StringComparison.Ordinal)));

        public Task AddAsync(PaymentIntent paymentIntent, CancellationToken cancellationToken)
        {
            _byId[paymentIntent.Id] = paymentIntent;
            return Task.CompletedTask;
        }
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

    private sealed class FakeSettlementAccountProvider : ISettlementLedgerAccountProvider
    {
        private readonly Dictionary<Guid, LedgerAccountId> _vendorAccounts = [];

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

        public Task<SettlementLedgerAccounts> GetSettlementAccountsAsync(
            Guid vendorId,
            Currency currency,
            CancellationToken cancellationToken) =>
            Task.FromResult(new SettlementLedgerAccounts(EscrowId, CommissionRevenueId, GetVendorAccountId(vendorId)));
    }
}
