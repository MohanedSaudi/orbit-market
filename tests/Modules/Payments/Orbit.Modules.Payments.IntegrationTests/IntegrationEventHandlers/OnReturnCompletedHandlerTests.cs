using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.IntegrationEventHandlers;
using Orbit.Modules.Payments.Application.Ledger;
using Orbit.Modules.Payments.Application.Ledger.ChargeCommission;
using Orbit.Modules.Payments.Application.Ledger.ReleaseEscrow;
using Orbit.Modules.Payments.Application.Ledger.ReverseEntry;
using Orbit.Modules.Payments.Application.PaymentIntents;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.Domain.PaymentIntents.Events;
using Orbit.Modules.Payments.IntegrationTests.Fixtures;

namespace Orbit.Modules.Payments.IntegrationTests.IntegrationEventHandlers;

public sealed class OnReturnCompletedHandlerTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task HandleAsync_CouponDiscountedLineReturnAfterSettlement_Refunds225ReversesCommission22_5AndDebitsVendor202_5()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid returnId = Guid.CreateVersion7();

        // Order with coupon: Line 1 gross 400 - 100 = 300 net; Line 2 gross 300 - 75 = 225 net.
        // Total = 525.00 EGP (52_500 piastres). Commission 10% -> 52.50 (5_250); Vendor net = 472.50 (47_250).
        PaymentIntent intent = SeedCapturedAndSettledOrder(
            h,
            orderGroupId,
            buyerId,
            storeId,
            subOrderId,
            shippingMinorUnits: 0,
            Currency.Egp,
            [
                CreateLine(grossMinorUnits: 40_000, discountMinorUnits: 10_000, netMinorUnits: 30_000, commissionRate: 0.10m, "EGP"),
                CreateLine(grossMinorUnits: 30_000, discountMinorUnits: 7_500, netMinorUnits: 22_500, commissionRate: 0.10m, "EGP"),
            ]);

        await h.Handler.HandleAsync(
            CreateContext(CreateEvent(returnId, subOrderId, orderGroupId, buyerId, storeId, refundMinorUnits: 22_500, "EGP")),
            ct);

        Assert.Equal(PaymentStatus.PartiallyRefunded, intent.Status);
        Assert.Equal(22_500, intent.RefundedAmount.MinorUnits);
        Assert.Equal(30_000, intent.RemainingRefundableAmount.MinorUnits);
        Assert.Equal(1, h.Gateway.RefundCalls);
        Assert.Equal(22_500, h.Gateway.LastRefundMinorUnits);
        Assert.Equal($"return-refund:{returnId:N}", h.Gateway.LastIdempotencyKey);
        Assert.Single(intent.DomainEvents.OfType<RefundIssuedDomainEvent>());

        JournalEntry reversal = Assert.Single(h.Journals.Entries, e => e.ReferenceType == "ReturnReversal");
        LedgerAccountId vendorPayableId = h.Accounts.GetVendorAccountId(storeId);
        Assert.Equal(22_500, reversal.TotalDebits.MinorUnits);
        Assert.Equal(22_500, reversal.TotalCredits.MinorUnits);
        Assert.Contains(reversal.Lines, l => l.LedgerAccountId == h.Accounts.CommissionRevenueId && l.Debit.MinorUnits == 2_250);
        Assert.Contains(reversal.Lines, l => l.LedgerAccountId == vendorPayableId && l.Debit.MinorUnits == 20_250);
        Assert.Contains(reversal.Lines, l => l.LedgerAccountId == h.Accounts.PlatformCashId && l.Credit.MinorUnits == 22_500);

        // Net ledger balances after return: Commission = 3_000 (10% of remaining 30_000), VendorPayable = 27_000 (90% of 30_000).
        Assert.Equal(3_000, h.GetCreditNormalBalance(h.Accounts.CommissionRevenueId));
        Assert.Equal(27_000, h.GetCreditNormalBalance(vendorPayableId));
    }

    [Fact]
    public async Task HandleAsync_WhenVendorAlreadyPaidOut_AllowsDebitCreatingNegativeReceivableRecoveredByFutureSettlement()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid returnId = Guid.CreateVersion7();

        SeedCapturedAndSettledOrder(
            h,
            orderGroupId,
            buyerId,
            storeId,
            subOrderId,
            shippingMinorUnits: 0,
            Currency.Egp,
            [
                CreateLine(40_000, 10_000, 30_000, 0.10m, "EGP"),
                CreateLine(30_000, 7_500, 22_500, 0.10m, "EGP"),
            ]);

        LedgerAccountId vendorPayableId = h.Accounts.GetVendorAccountId(storeId);
        // Simulate vendor payout draining entire 47_250 balance to 0 before return completes.
        h.Journals.Entries.Add(JournalEntry.Post(
            "PayoutSent",
            Guid.CreateVersion7().ToString("D"),
            "payout:drain-1",
            "Vendor payout settled",
            [
                JournalLineInput.Debit(vendorPayableId, Money.FromMinorUnits(47_250, Currency.Egp).Value),
                JournalLineInput.Credit(h.Accounts.PlatformCashId, Money.FromMinorUnits(47_250, Currency.Egp).Value),
            ],
            h.Clock).Value);
        Assert.Equal(0, h.GetCreditNormalBalance(vendorPayableId));

        await h.Handler.HandleAsync(
            CreateContext(CreateEvent(returnId, subOrderId, orderGroupId, buyerId, storeId, refundMinorUnits: 22_500, "EGP")),
            ct);

        // Vendor balance goes negative (-20_250 receivable) rather than blocking buyer refund.
        Assert.Equal(-20_250, h.GetCreditNormalBalance(vendorPayableId));

        // Future order settlement (+36_000 vendor net) automatically recovers the 20_250 receivable -> +15_750 payable.
        SeedCapturedAndSettledOrder(
            h,
            Guid.CreateVersion7(),
            buyerId,
            storeId,
            Guid.CreateVersion7(),
            shippingMinorUnits: 0,
            Currency.Egp,
            [CreateLine(40_000, 0, 40_000, 0.10m, "EGP")]);

        Assert.Equal(15_750, h.GetCreditNormalBalance(vendorPayableId));
    }

    [Fact]
    public async Task HandleAsync_MultiplePartialReturnsOnSameSubOrder_AppendCleanlyAndReconcileToZero()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();

        PaymentIntent intent = SeedCapturedAndSettledOrder(
            h,
            orderGroupId,
            buyerId,
            storeId,
            subOrderId,
            shippingMinorUnits: 0,
            Currency.Egp,
            [
                CreateLine(40_000, 10_000, 30_000, 0.05m, "EGP"), // R2 mixed rate: 5% -> 1_500
                CreateLine(30_000, 7_500, 22_500, 0.10m, "EGP"),  // R2 mixed rate: 10% -> 2_250
            ]);

        await h.Handler.HandleAsync(
            CreateContext(CreateEvent(Guid.CreateVersion7(), subOrderId, orderGroupId, buyerId, storeId, 22_500, "EGP")),
            ct);
        await h.Handler.HandleAsync(
            CreateContext(CreateEvent(Guid.CreateVersion7(), subOrderId, orderGroupId, buyerId, storeId, 30_000, "EGP")),
            ct);

        Assert.Equal(PaymentStatus.Refunded, intent.Status);
        Assert.Equal(52_500, intent.RefundedAmount.MinorUnits);
        Assert.Equal(0, h.GetCreditNormalBalance(h.Accounts.CommissionRevenueId));
        Assert.Equal(0, h.GetCreditNormalBalance(h.Accounts.GetVendorAccountId(storeId)));
    }

    [Fact]
    public async Task HandleAsync_PreSettlementReturnWhileStillInEscrow_RefundsFromEscrowWithoutCommissionReversal()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid returnId = Guid.CreateVersion7();

        PaymentIntent intent = SeedCapturedOnlyOrder(
            h,
            orderGroupId,
            buyerId,
            storeId,
            subOrderId,
            shippingMinorUnits: 0,
            Currency.Egp,
            [
                CreateLine(40_000, 10_000, 30_000, 0.10m, "EGP"),
                CreateLine(30_000, 7_500, 22_500, 0.10m, "EGP"),
            ]);

        await h.Handler.HandleAsync(
            CreateContext(CreateEvent(returnId, subOrderId, orderGroupId, buyerId, storeId, 22_500, "EGP")),
            ct);

        Assert.Equal(PaymentStatus.PartiallyRefunded, intent.Status);
        Assert.Equal(22_500, intent.RefundedAmount.MinorUnits);
        JournalEntry refundEntry = Assert.Single(h.Journals.Entries, e => e.ReferenceType == "PaymentRefund");
        Assert.Contains(refundEntry.Lines, l => l.LedgerAccountId == h.Accounts.EscrowId && l.Debit.MinorUnits == 22_500);
        Assert.Contains(refundEntry.Lines, l => l.LedgerAccountId == h.Accounts.PlatformCashId && l.Credit.MinorUnits == 22_500);
        Assert.Equal(30_000, h.GetCreditNormalBalance(h.Accounts.EscrowId));
        Assert.Equal(0, h.GetCreditNormalBalance(h.Accounts.CommissionRevenueId));
    }

    [Fact]
    public async Task HandleAsync_IdempotentReplay_DoesNotDoubleRefundOrDuplicateJournalEntries()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid returnId = Guid.CreateVersion7();

        SeedCapturedAndSettledOrder(
            h,
            orderGroupId,
            buyerId,
            storeId,
            subOrderId,
            shippingMinorUnits: 0,
            Currency.Egp,
            [CreateLine(30_000, 7_500, 22_500, 0.10m, "EGP")]);

        ReturnCompletedIntegrationEvent firstEvent = CreateEvent(returnId, subOrderId, orderGroupId, buyerId, storeId, 22_500, "EGP");
        ReturnCompletedIntegrationEvent replayWithNewEventId = firstEvent with { EventId = Guid.CreateVersion7() };

        await h.Handler.HandleAsync(CreateContext(firstEvent), ct);
        await h.Handler.HandleAsync(CreateContext(replayWithNewEventId), ct);

        Assert.Equal(1, h.Gateway.RefundCalls);
        Assert.Single(h.Journals.Entries, e => e.ReferenceType == "ReturnReversal");
    }

    [Fact]
    public async Task HandleAsync_InvalidPayloadOrTransientErrors_ThrowExpectedExceptionTypes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();

        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            h.Handler.HandleAsync(CreateContext(CreateEvent(Guid.Empty, subOrderId, orderGroupId, buyerId, storeId, 100, "EGP")), ct));

        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            h.Handler.HandleAsync(CreateContext(CreateEvent(Guid.CreateVersion7(), subOrderId, orderGroupId, buyerId, storeId, 100, "EGP")), ct));

        // Zero refund amount -> no-op.
        await h.Handler.HandleAsync(CreateContext(CreateEvent(Guid.CreateVersion7(), subOrderId, orderGroupId, buyerId, storeId, 0, "EGP")), ct);
        Assert.Equal(0, h.Gateway.RefundCalls);

        // Gateway failure -> retryable InvalidOperationException without mutating intent or ledger.
        PaymentIntent intent = SeedCapturedAndSettledOrder(
            h,
            orderGroupId,
            buyerId,
            storeId,
            subOrderId,
            shippingMinorUnits: 0,
            Currency.Egp,
            [CreateLine(22_500, 0, 22_500, 0.10m, "EGP")]);
        h.Gateway.NextFailure = Error.Failure("Payments.Timeout", "Gateway timeout");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            h.Handler.HandleAsync(CreateContext(CreateEvent(Guid.CreateVersion7(), subOrderId, orderGroupId, buyerId, storeId, 22_500, "EGP")), ct));

        Assert.Equal(0, intent.RefundedAmount.MinorUnits);
        Assert.DoesNotContain(h.Journals.Entries, e => e.ReferenceType == "ReturnReversal");
    }

    [Fact]
    public void Calculator_ExcludesShippingAndUsesBankersRoundingForThreeDecimalCurrency()
    {
        Guid subOrderId = Guid.CreateVersion7();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();

        // Shipping excluded: net goods = 52_500, shipping = 5_000, total = 57_500; 10% commission = 5_250.
        // Full return including shipping (57_500) must reverse 5_250 commission and debit vendor 52_250.
        SubOrderSummaryDto withShipping = BuildSummary(
            subOrderId,
            orderGroupId,
            Guid.CreateVersion7(),
            storeId,
            subtotalMinorUnits: 52_500,
            shippingFeeMinorUnits: 5_000,
            "EGP",
            [CreateLine(52_500, 0, 52_500, 0.10m, "EGP")]);

        Result<ReturnCommissionReversalBreakdown> fullWithShipping =
            ReturnCommissionReversalCalculator.Calculate(withShipping, Currency.Egp, refundMinorUnits: 57_500, settledCommissionMinorUnits: 5_250);
        Assert.True(fullWithShipping.IsSuccess);
        Assert.Equal(5_250, fullWithShipping.Value.CommissionReversal.MinorUnits);
        Assert.Equal(52_250, fullWithShipping.Value.VendorDebit.MinorUnits);

        // KWD (3 decimals): two identical 105 fils lines = 210 fils, 10% commission = 21 fils.
        // Returning 105 fils -> 21 * 105 / 210 = 10.5 -> banker's rounds to 10 fils commission, 95 fils vendor debit.
        SubOrderSummaryDto kwdOrder = BuildSummary(
            subOrderId,
            orderGroupId,
            Guid.CreateVersion7(),
            storeId,
            subtotalMinorUnits: 210,
            shippingFeeMinorUnits: 0,
            "KWD",
            [
                CreateLine(105, 0, 105, 0.10m, "KWD"),
                CreateLine(105, 0, 105, 0.10m, "KWD"),
            ]);

        Result<ReturnCommissionReversalBreakdown> kwdHalf =
            ReturnCommissionReversalCalculator.Calculate(kwdOrder, Currency.Kwd, refundMinorUnits: 105, settledCommissionMinorUnits: 21);
        Assert.True(kwdHalf.IsSuccess);
        Assert.Equal(10, kwdHalf.Value.CommissionReversal.MinorUnits);
        Assert.Equal(95, kwdHalf.Value.VendorDebit.MinorUnits);
    }

    private static PaymentIntent SeedCapturedOnlyOrder(
        Harness h,
        Guid orderGroupId,
        Guid buyerId,
        Guid storeId,
        Guid subOrderId,
        long shippingMinorUnits,
        Currency currency,
        IReadOnlyList<OrderLineDto> lines)
    {
        long subtotal = lines.Where(l => !l.IsCancelled).Sum(l => l.PriceSnapshot.NetAmountMinorUnits);
        long total = subtotal + shippingMinorUnits;
        Money money = Money.FromMinorUnits(total, currency).Value;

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

        h.Journals.Entries.Add(JournalEntry.Post(
            "PaymentCapture",
            intent.Id.Value.ToString("D"),
            $"cap:seed:{orderGroupId:N}",
            "Seed capture",
            [
                JournalLineInput.Debit(h.Accounts.PlatformCashId, money),
                JournalLineInput.Credit(h.Accounts.EscrowId, money),
            ],
            h.Clock).Value);

        h.Ordering.Seed(BuildSummary(subOrderId, orderGroupId, buyerId, storeId, subtotal, shippingMinorUnits, currency.Code, lines));
        return intent;
    }

    private static PaymentIntent SeedCapturedAndSettledOrder(
        Harness h,
        Guid orderGroupId,
        Guid buyerId,
        Guid storeId,
        Guid subOrderId,
        long shippingMinorUnits,
        Currency currency,
        IReadOnlyList<OrderLineDto> lines)
    {
        PaymentIntent intent = SeedCapturedOnlyOrder(h, orderGroupId, buyerId, storeId, subOrderId, shippingMinorUnits, currency, lines);
        SubOrderSummaryDto summary = h.Ordering.Get(subOrderId);
        EscrowSettlementBreakdown breakdown = EscrowSettlementCalculator.Calculate(summary, currency).Value;

        if (breakdown.Commission.MinorUnits > 0)
        {
            Assert.True(h.ChargeCommissionHandler.HandleAsync(
                new ChargeCommissionCommand(subOrderId, storeId, breakdown.Commission.MinorUnits, currency.Code, $"commission:{subOrderId:N}", "Commission"),
                CancellationToken.None).GetAwaiter().GetResult().IsSuccess);
        }

        if (breakdown.VendorNet.MinorUnits > 0)
        {
            Assert.True(h.ReleaseEscrowHandler.HandleAsync(
                new ReleaseEscrowCommand(subOrderId, storeId, breakdown.VendorNet.MinorUnits, currency.Code, $"escrow-release:{subOrderId:N}", "Release"),
                CancellationToken.None).GetAwaiter().GetResult().IsSuccess);
        }

        return intent;
    }

    private static OrderLineDto CreateLine(
        long grossMinorUnits,
        long discountMinorUnits,
        long netMinorUnits,
        decimal commissionRate,
        string currencyCode) =>
        new(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "SKU-RET",
            1,
            IsCancelled: false,
            new OrderLinePriceSnapshotDto(
                grossMinorUnits,
                grossMinorUnits,
                discountMinorUnits,
                netMinorUnits,
                0.14m,
                0,
                commissionRate,
                currencyCode,
                BaseNow));

    private static SubOrderSummaryDto BuildSummary(
        Guid subOrderId,
        Guid orderGroupId,
        Guid buyerId,
        Guid storeId,
        long subtotalMinorUnits,
        long shippingFeeMinorUnits,
        string currencyCode,
        IReadOnlyList<OrderLineDto> lines) =>
        new(
            subOrderId,
            orderGroupId,
            buyerId,
            storeId,
            "Returned",
            subtotalMinorUnits,
            shippingFeeMinorUnits,
            subtotalMinorUnits + shippingFeeMinorUnits,
            currencyCode,
            new OrderAddressDto("Mona", "+201001234567", "14 Maadi St", null, "Cairo", "EG-C", "11728", "EG"),
            BaseNow,
            BaseNow,
            lines);

    private static ReturnCompletedIntegrationEvent CreateEvent(
        Guid returnRequestId,
        Guid subOrderId,
        Guid orderGroupId,
        Guid buyerId,
        Guid storeId,
        long refundMinorUnits,
        string currencyCode) =>
        new(
            EventId: Guid.CreateVersion7(),
            OccurredAt: BaseNow,
            ReturnRequestId: returnRequestId,
            SubOrderId: subOrderId,
            OrderGroupId: orderGroupId,
            BuyerId: buyerId,
            StoreId: storeId,
            Reason: "Damaged",
            RefundMinorUnits: refundMinorUnits,
            CurrencyCode: currencyCode,
            ResolutionNote: "Line 2 returned");

    private static ConsumeContext<ReturnCompletedIntegrationEvent> CreateContext(ReturnCompletedIntegrationEvent message) =>
        new(
            Message: message,
            EventId: message.EventId,
            EventType: OrderingEventTypes.ReturnCompleted,
            Version: 1,
            OccurredAt: message.OccurredAt,
            AggregateId: message.ReturnRequestId.ToString("D"),
            AggregateVersion: 1,
            CorrelationId: null,
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);

    private sealed class Harness
    {
        public Harness()
        {
            Clock = new MutableTimeProvider(BaseNow);
            Intents = new InMemoryPaymentIntentRepository();
            Journals = new InMemoryJournalEntryRepository();
            Accounts = new FakeLedgerAccounts();
            Ordering = new FakeOrderingApi();
            Gateway = new FakePaymentProviderGateway();
            PaymentLedgerPoster poster = new(Accounts, Journals, Clock);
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
            PostReturnReversalHandler = new PostReturnReversalCommandHandler(
                Accounts,
                Accounts,
                Journals,
                Clock,
                NullLogger<PostReturnReversalCommandHandler>.Instance);
            Handler = new OnReturnCompletedHandler(
                Ordering,
                Intents,
                Journals,
                Gateway,
                poster,
                PostReturnReversalHandler,
                Clock,
                NullLogger<OnReturnCompletedHandler>.Instance);
        }

        public MutableTimeProvider Clock { get; }

        public InMemoryPaymentIntentRepository Intents { get; }

        public InMemoryJournalEntryRepository Journals { get; }

        public FakeLedgerAccounts Accounts { get; }

        public FakeOrderingApi Ordering { get; }

        public FakePaymentProviderGateway Gateway { get; }

        public ChargeCommissionCommandHandler ChargeCommissionHandler { get; }

        public ReleaseEscrowCommandHandler ReleaseEscrowHandler { get; }

        public PostReturnReversalCommandHandler PostReturnReversalHandler { get; }

        public OnReturnCompletedHandler Handler { get; }

        public long GetCreditNormalBalance(LedgerAccountId accountId) =>
            Journals.Entries
                .SelectMany(e => e.Lines)
                .Where(l => l.LedgerAccountId == accountId)
                .Sum(l => l.CreditMinorUnits - l.DebitMinorUnits);
    }

    private sealed class FakeOrderingApi : IOrderingApi
    {
        private readonly Dictionary<Guid, SubOrderSummaryDto> _subOrders = [];

        public void Seed(SubOrderSummaryDto summary) => _subOrders[summary.SubOrderId] = summary;

        public SubOrderSummaryDto Get(Guid subOrderId) => _subOrders[subOrderId];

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

    private sealed class FakePaymentProviderGateway : IPaymentProviderGateway
    {
        public string ProviderName => "paymob";

        public Error? NextFailure { get; set; }

        public int RefundCalls { get; private set; }

        public long LastRefundMinorUnits { get; private set; }

        public string? LastIdempotencyKey { get; private set; }

        public CaptureMode ResolveCaptureMode(PaymentMethod paymentMethod) =>
            paymentMethod == PaymentMethod.Card ? CaptureMode.AuthThenCapture : CaptureMode.CaptureAtCheckout;

        public Task<Result<ProviderInitiationResult>> InitiatePaymentAsync(ProviderInitiatePaymentRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<ProviderOperationResult>> CapturePaymentAsync(ProviderCapturePaymentRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<ProviderOperationResult>> VoidAuthorizationAsync(ProviderVoidPaymentRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<ProviderOperationResult>> RefundPaymentAsync(ProviderRefundPaymentRequest request, CancellationToken cancellationToken)
        {
            RefundCalls++;
            LastRefundMinorUnits = request.Amount.MinorUnits;
            LastIdempotencyKey = request.IdempotencyKey;
            return NextFailure is not null
                ? Task.FromResult(Result.Failure<ProviderOperationResult>(NextFailure))
                : Task.FromResult(Result.Success(new ProviderOperationResult(request.ProviderReference, request.IdempotencyKey)));
        }
    }
}
