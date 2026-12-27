using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.Disputes;
using Orbit.Modules.Payments.Application.Disputes.SupportRefunds;
using Orbit.Modules.Payments.Application.IntegrationEventHandlers;
using Orbit.Modules.Payments.Application.Ledger;
using Orbit.Modules.Payments.Application.Ledger.ChargeCommission;
using Orbit.Modules.Payments.Application.Ledger.ReleaseEscrow;
using Orbit.Modules.Payments.Application.PaymentIntents;
using Orbit.Modules.Payments.Domain.Disputes;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.IntegrationTests.Fixtures;

namespace Orbit.Modules.Payments.IntegrationTests.IntegrationEventHandlers;

public sealed class MultiVendorPartialCaptureCancelAndSupportRefundTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task C03_UnshippedVendorCancel_AfterSiblingShipped_DoesNotRefundSiblingEscrowAndSettlesCleanly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestHarness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid vendorA = Guid.CreateVersion7();
        Guid vendorB = Guid.CreateVersion7();
        Guid subOrderA = Guid.CreateVersion7();
        Guid subOrderB = Guid.CreateVersion7();

        PaymentIntent intent = h.SeedAuthorizedIntent(orderGroupId, buyerId, 30_000);
        h.Ordering.SeedSubOrder(subOrderA, orderGroupId, buyerId, vendorA, "Shipped", 12_000, 0.10m);
        h.Ordering.SeedSubOrder(subOrderB, orderGroupId, buyerId, vendorB, "Cancelled", 10_000, 0.10m);

        // 1. Vendor A ships -> partially captures 12,000 into Escrow.
        await h.ShipHandler.HandleAsync(CreateShipmentContext(Guid.CreateVersion7(), subOrderA, vendorA), ct);
        Assert.Equal(PaymentStatus.PartiallyCaptured, intent.Status);
        Assert.Equal(12_000, intent.RemainingRefundableAmount.MinorUnits);

        // 2. Unshipped Vendor B (10,000 <= 12,000!) cancels -> must NOT refund Vendor A's captured escrow.
        await h.CancelHandler.HandleAsync(CreateCancelContext(subOrderB, orderGroupId, buyerId, vendorB, 10_000), ct);
        Assert.Equal(0, h.Gateway.RefundCalls);
        Assert.Equal(12_000, intent.RemainingRefundableAmount.MinorUnits);
        Assert.Equal(PaymentStatus.PartiallyCaptured, intent.Status);

        // 3. Vendor A's return window closes -> settles full 12,000 (1,200 commission + 10,800 vendor net) with 0 escrow drift.
        await h.WindowClosedHandler.HandleAsync(CreateWindowClosedContext(subOrderA, orderGroupId, vendorA, 12_000), ct);

        Assert.Equal(0, h.GetAccountNetCredit(h.Accounts.EscrowId));
        Assert.Equal(1_200, h.GetAccountNetCredit(h.Accounts.CommissionRevenueId));
        Assert.Equal(10_800, h.GetAccountNetCredit(h.Accounts.GetVendorPayableId(vendorA)));
        h.AssertTrialBalanceZero();
    }

    [Fact]
    public async Task H01_VendorAShippedAndRefunded_BeforeVendorBShips_StillCapturesAndSettlesVendorB()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestHarness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid vendorA = Guid.CreateVersion7();
        Guid vendorB = Guid.CreateVersion7();
        Guid subOrderA = Guid.CreateVersion7();
        Guid subOrderB = Guid.CreateVersion7();

        PaymentIntent intent = h.SeedAuthorizedIntent(orderGroupId, buyerId, 30_000);
        h.Ordering.SeedSubOrder(subOrderA, orderGroupId, buyerId, vendorA, "Shipped", 12_000, 0.10m);
        h.Ordering.SeedSubOrder(subOrderB, orderGroupId, buyerId, vendorB, "Shipped", 18_000, 0.10m);

        // 1. Vendor A ships -> captures 12,000.
        await h.ShipHandler.HandleAsync(CreateShipmentContext(Guid.CreateVersion7(), subOrderA, vendorA), ct);
        Assert.Equal(PaymentStatus.PartiallyCaptured, intent.Status);

        // 2. Vendor A is fully cancelled/refunded (12,000) -> PaymentIntent enters Refunded while 18,000 remains capturable.
        await h.CancelHandler.HandleAsync(CreateCancelContext(subOrderA, orderGroupId, buyerId, vendorA, 12_000), ct);
        Assert.Equal(PaymentStatus.Refunded, intent.Status);
        Assert.Equal(18_000, intent.RemainingCapturableAmount.MinorUnits);

        // 3. Vendor B ships -> must still capture Vendor B's 18,000!
        await h.ShipHandler.HandleAsync(CreateShipmentContext(Guid.CreateVersion7(), subOrderB, vendorB), ct);
        Assert.Equal(2, h.Gateway.CaptureCalls);
        Assert.Equal(30_000, intent.CapturedAmount.MinorUnits);
        Assert.Equal(18_000, intent.RemainingRefundableAmount.MinorUnits);
        Assert.Equal(PaymentStatus.PartiallyRefunded, intent.Status);

        // 4. Vendor B's return window closes -> settles exact 18,000 (1,800 commission + 16,200 vendor net).
        await h.WindowClosedHandler.HandleAsync(CreateWindowClosedContext(subOrderB, orderGroupId, vendorB, 18_000), ct);

        Assert.Equal(0, h.GetAccountNetCredit(h.Accounts.EscrowId));
        Assert.Equal(1_800, h.GetAccountNetCredit(h.Accounts.CommissionRevenueId));
        Assert.Equal(16_200, h.GetAccountNetCredit(h.Accounts.GetVendorPayableId(vendorB)));
        h.AssertTrialBalanceZero();
    }

    [Fact]
    public async Task H02_PreSettlementVendorBalanceSupportRefund_DebitsEscrowAndSettlesRemainingCleanly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestHarness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid vendorA = Guid.CreateVersion7();
        Guid subOrderA = Guid.CreateVersion7();
        Guid agentId = Guid.CreateVersion7();

        PaymentIntent intent = h.SeedCapturedIntent(orderGroupId, buyerId, 10_000);
        h.Ordering.SeedSubOrder(subOrderA, orderGroupId, buyerId, vendorA, "Delivered", 10_000, 0.10m);

        // Issue pre-settlement partial support refund (2,000, VendorBalance) while SubOrder is Delivered.
        SupportRefundRequest refundRequest = SupportRefundRequest.Open(
            intent.Id,
            orderGroupId,
            subOrderA,
            buyerId,
            vendorA,
            Money.FromMinorUnits(2_000, Currency.Egp).Value,
            Money.FromMinorUnits(5_000, Currency.Egp).Value,
            SupportRefundOrderEligibility.DeliveredWindowOpen,
            "Damaged accessory partial refund",
            agentId,
            "Support",
            h.Clock).Value;

        Result exec = await h.SupportExecutor.ExecuteAsync(refundRequest, intent, agentId, "Support", ct);
        Assert.True(exec.IsSuccess);

        // Must debit EscrowLiability (not VendorPayable) pre-settlement.
        JournalEntry supportEntry = Assert.Single(h.Journals.Entries, e => e.ReferenceType == "SupportRefund");
        Assert.Contains(supportEntry.Lines, l => l.LedgerAccountId == h.Accounts.EscrowId && l.DebitMinorUnits == 2_000);
        Assert.DoesNotContain(supportEntry.Lines, l => l.LedgerAccountId == h.Accounts.GetVendorPayableId(vendorA));

        // Return window closes -> must NOT throw NonRetryableIntegrationEventException; settles remaining 8,000 (1,000 commission + 7,000 vendor net).
        await h.WindowClosedHandler.HandleAsync(CreateWindowClosedContext(subOrderA, orderGroupId, vendorA, 10_000), ct);

        Assert.Equal(0, h.GetAccountNetCredit(h.Accounts.EscrowId));
        Assert.Equal(1_000, h.GetAccountNetCredit(h.Accounts.CommissionRevenueId));
        Assert.Equal(7_000, h.GetAccountNetCredit(h.Accounts.GetVendorPayableId(vendorA)));
        Assert.Equal(8_000, h.GetAccountNetDebit(h.Accounts.PlatformCashId));
        h.AssertTrialBalanceZero();
    }

    [Fact]
    public async Task H02_PreSettlementPlatformGoodwillSupportRefund_DoesNotReduceVendorReleasableEscrow()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestHarness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid vendorA = Guid.CreateVersion7();
        Guid subOrderA = Guid.CreateVersion7();
        Guid agentId = Guid.CreateVersion7();
        Guid financeId = Guid.CreateVersion7();

        PaymentIntent intent = h.SeedCapturedIntent(orderGroupId, buyerId, 10_000);
        h.Ordering.SeedSubOrder(subOrderA, orderGroupId, buyerId, vendorA, "Delivered", 10_000, 0.10m);

        // Platform goodwill refund (1,500) approved by Finance before ReturnWindowClosed job runs.
        SupportRefundRequest goodwillRequest = SupportRefundRequest.Open(
            intent.Id,
            orderGroupId,
            subOrderA,
            buyerId,
            vendorA,
            Money.FromMinorUnits(1_500, Currency.Egp).Value,
            Money.FromMinorUnits(5_000, Currency.Egp).Value,
            SupportRefundOrderEligibility.WindowClosed,
            "Platform goodwill retention credit",
            agentId,
            "Support",
            h.Clock).Value;
        Assert.True(goodwillRequest.Approve(financeId, "Finance", "Approved", h.Clock).IsSuccess);

        Result exec = await h.SupportExecutor.ExecuteAsync(goodwillRequest, intent, financeId, "Finance", ct);
        Assert.True(exec.IsSuccess);

        JournalEntry goodwillEntry = Assert.Single(h.Journals.Entries, e => e.ReferenceType == "GoodwillRefund");
        Assert.Contains(goodwillEntry.Lines, l => l.LedgerAccountId == h.Accounts.GoodwillExpenseId && l.DebitMinorUnits == 1_500);
        Assert.DoesNotContain(goodwillEntry.Lines, l => l.LedgerAccountId == h.Accounts.EscrowId);

        // Return window closes -> must settle full 10,000 vendor escrow (1,000 commission + 9,000 vendor net).
        await h.WindowClosedHandler.HandleAsync(CreateWindowClosedContext(subOrderA, orderGroupId, vendorA, 10_000), ct);

        Assert.Equal(0, h.GetAccountNetCredit(h.Accounts.EscrowId));
        Assert.Equal(1_000, h.GetAccountNetCredit(h.Accounts.CommissionRevenueId));
        Assert.Equal(9_000, h.GetAccountNetCredit(h.Accounts.GetVendorPayableId(vendorA)));
        Assert.Equal(1_500, h.GetAccountNetDebit(h.Accounts.GoodwillExpenseId));
        Assert.Equal(8_500, h.GetAccountNetDebit(h.Accounts.PlatformCashId));
        h.AssertTrialBalanceZero();
    }

    private static ConsumeContext<ShipmentCreatedIntegrationEvent> CreateShipmentContext(
        Guid shipmentId,
        Guid subOrderId,
        Guid storeId) =>
        new(
            new ShipmentCreatedIntegrationEvent(Guid.CreateVersion7(), BaseNow, shipmentId, subOrderId, storeId, "bosta", "TRK-1"),
            Guid.CreateVersion7(),
            FulfillmentEventTypes.ShipmentCreated,
            1,
            BaseNow,
            shipmentId.ToString("D"),
            1,
            null,
            null,
            null,
            1,
            0);

    private static ConsumeContext<OrderCancelledIntegrationEvent> CreateCancelContext(
        Guid subOrderId,
        Guid orderGroupId,
        Guid buyerId,
        Guid storeId,
        long refundableMinorUnits) =>
        new(
            new OrderCancelledIntegrationEvent(Guid.CreateVersion7(), BaseNow, subOrderId, orderGroupId, buyerId, storeId, refundableMinorUnits, "EGP", "Vendor cancelled"),
            Guid.CreateVersion7(),
            OrderingEventTypes.OrderCancelled,
            1,
            BaseNow,
            subOrderId.ToString("D"),
            1,
            null,
            null,
            null,
            1,
            0);

    private static ConsumeContext<ReturnWindowClosedIntegrationEvent> CreateWindowClosedContext(
        Guid subOrderId,
        Guid orderGroupId,
        Guid storeId,
        long totalMinorUnits) =>
        new(
            new ReturnWindowClosedIntegrationEvent(Guid.CreateVersion7(), BaseNow, subOrderId, orderGroupId, storeId, totalMinorUnits, "EGP"),
            Guid.CreateVersion7(),
            OrderingEventTypes.ReturnWindowClosed,
            1,
            BaseNow,
            subOrderId.ToString("D"),
            1,
            null,
            null,
            null,
            1,
            0);

    private sealed class TestHarness : IDisposable
    {
        public TestHarness()
        {
            Clock = new MutableTimeProvider(BaseNow);
            Intents = new InMemoryPaymentIntentRepo();
            Journals = new InMemoryJournalRepo();
            Accounts = new FakeLedgerAccounts();
            Gateway = new FakeGateway();
            Ordering = new FakeOrderingApi();
            PaymentLedgerPoster poster = new(Accounts, Journals, Clock);

            ShipHandler = new OnShipmentCreatedHandler(
                Ordering,
                Intents,
                Gateway,
                poster,
                Clock,
                NullLogger<OnShipmentCreatedHandler>.Instance,
                Journals);

            CancelHandler = new OnOrderCancelledHandler(
                Intents,
                Gateway,
                poster,
                Clock,
                NullLogger<OnOrderCancelledHandler>.Instance,
                Journals);

            ChargeCommissionCommandHandler chargeCommission = new(
                Accounts,
                Journals,
                Clock,
                NullLogger<ChargeCommissionCommandHandler>.Instance);
            ReleaseEscrowCommandHandler releaseEscrow = new(
                Accounts,
                Journals,
                Clock,
                NullLogger<ReleaseEscrowCommandHandler>.Instance);

            WindowClosedHandler = new OnReturnWindowClosedHandler(
                Ordering,
                Intents,
                chargeCommission,
                releaseEscrow,
                NullLogger<OnReturnWindowClosedHandler>.Instance,
                Journals);

            SupportExecutor = new SupportRefundExecutor(
                Gateway,
                Accounts,
                Journals,
                Clock,
                Accounts);
        }

        public MutableTimeProvider Clock { get; }
        public InMemoryPaymentIntentRepo Intents { get; }
        public InMemoryJournalRepo Journals { get; }
        public FakeLedgerAccounts Accounts { get; }
        public FakeGateway Gateway { get; }
        public FakeOrderingApi Ordering { get; }
        public OnShipmentCreatedHandler ShipHandler { get; }
        public OnOrderCancelledHandler CancelHandler { get; }
        public OnReturnWindowClosedHandler WindowClosedHandler { get; }
        public SupportRefundExecutor SupportExecutor { get; }

        public PaymentIntent SeedAuthorizedIntent(Guid orderGroupId, Guid buyerId, long minorUnits)
        {
            PaymentIntent intent = PaymentIntent.Create(
                orderGroupId,
                buyerId,
                Money.FromMinorUnits(minorUnits, Currency.Egp).Value,
                PaymentMethod.Card,
                CaptureMode.AuthThenCapture,
                $"idem-{orderGroupId:N}",
                Clock).Value;
            Assert.True(intent.Authorize(ProviderReference.Create("paymob", $"auth-{orderGroupId:N}").Value, Clock).IsSuccess);
            Intents.Seed(intent);
            return intent;
        }

        public PaymentIntent SeedCapturedIntent(Guid orderGroupId, Guid buyerId, long minorUnits)
        {
            Money amount = Money.FromMinorUnits(minorUnits, Currency.Egp).Value;
            PaymentIntent intent = PaymentIntent.Create(
                orderGroupId,
                buyerId,
                amount,
                PaymentMethod.Meeza,
                CaptureMode.CaptureAtCheckout,
                $"idem-{orderGroupId:N}",
                Clock).Value;
            Assert.True(intent.Capture(amount, ProviderReference.Create("paymob", $"cap-{orderGroupId:N}").Value, Clock).IsSuccess);
            Intents.Seed(intent);

            // Mirror checkout capture ledger entry: DR PlatformCash / CR EscrowLiability.
            JournalEntry capEntry = JournalEntry.Post(
                "PaymentCapture",
                intent.Id.Value.ToString("D"),
                $"cap:checkout:{orderGroupId:N}",
                "Checkout capture into escrow",
                [
                    JournalLineInput.Debit(Accounts.PlatformCashId, amount, "Gateway cash captured"),
                    JournalLineInput.Credit(Accounts.EscrowId, amount, "Escrow credited"),
                ],
                Clock).Value;
            Journals.Entries.Add(capEntry);
            return intent;
        }

        public long GetAccountNetCredit(LedgerAccountId accountId) =>
            Journals.Entries.SelectMany(e => e.Lines)
                .Where(l => l.LedgerAccountId == accountId)
                .Sum(l => l.CreditMinorUnits - l.DebitMinorUnits);

        public long GetAccountNetDebit(LedgerAccountId accountId) =>
            Journals.Entries.SelectMany(e => e.Lines)
                .Where(l => l.LedgerAccountId == accountId)
                .Sum(l => l.DebitMinorUnits - l.CreditMinorUnits);

        public void AssertTrialBalanceZero()
        {
            long debits = Journals.Entries.SelectMany(e => e.Lines).Sum(l => l.DebitMinorUnits);
            long credits = Journals.Entries.SelectMany(e => e.Lines).Sum(l => l.CreditMinorUnits);
            Assert.Equal(debits, credits);
        }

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
            string status,
            long totalMinorUnits,
            decimal commissionRate)
        {
            OrderLineDto line = new(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                "SKU-MV",
                1,
                IsCancelled: false,
                new OrderLinePriceSnapshotDto(
                    totalMinorUnits,
                    totalMinorUnits,
                    0,
                    totalMinorUnits,
                    0.14m,
                    0,
                    commissionRate,
                    "EGP",
                    BaseNow));

            _subOrders[subOrderId] = new SubOrderSummaryDto(
                subOrderId,
                orderGroupId,
                buyerId,
                storeId,
                status,
                totalMinorUnits,
                0,
                totalMinorUnits,
                "EGP",
                new OrderAddressDto("Buyer", "+201001234567", "14 Maadi St", null, "Cairo", "EG-C", "11728", "EG"),
                BaseNow,
                BaseNow.AddDays(14),
                [line]);
        }

        public Task<SubOrderSummaryDto?> GetSubOrderSummaryAsync(Guid subOrderId, CancellationToken cancellationToken) =>
            Task.FromResult(_subOrders.GetValueOrDefault(subOrderId));

        public Task<bool> HasBuyerDeliveredSkuAsync(Guid buyerId, Guid skuId, CancellationToken cancellationToken) =>
            Task.FromResult(false);
    }

    private sealed class InMemoryPaymentIntentRepo : IPaymentIntentRepository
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

    private sealed class InMemoryJournalRepo : IJournalEntryRepository
    {
        public List<JournalEntry> Entries { get; } = [];

        public Task<JournalEntry?> GetByIdAsync(JournalEntryId id, CancellationToken cancellationToken) =>
            Task.FromResult(Entries.FirstOrDefault(x => x.Id == id));

        public Task<JournalEntry?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(Entries.FirstOrDefault(x => string.Equals(x.IdempotencyKey, idempotencyKey, StringComparison.Ordinal)));

        public Task<IReadOnlyList<JournalEntry>> GetByIdempotencyKeyPrefixAsync(string prefix, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<JournalEntry>>(
                [.. Entries.Where(x => x.IdempotencyKey.StartsWith(prefix, StringComparison.Ordinal))]);

        public Task<bool> ExistsReversalForAsync(JournalEntryId originalEntryId, CancellationToken cancellationToken) =>
            Task.FromResult(Entries.Any(x => x.ReversedEntryId == originalEntryId));

        public Task AddAsync(JournalEntry entry, CancellationToken cancellationToken)
        {
            Entries.Add(entry);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeLedgerAccounts :
        IPlatformLedgerAccountProvider,
        ISettlementLedgerAccountProvider,
        IDisputeLedgerAccountProvider
    {
        private readonly Dictionary<Guid, LedgerAccountId> _vendorPayables = [];

        public LedgerAccountId PlatformCashId { get; } = LedgerAccountId.From(Guid.CreateVersion7());
        public LedgerAccountId EscrowId { get; } = LedgerAccountId.From(Guid.CreateVersion7());
        public LedgerAccountId CommissionRevenueId { get; } = LedgerAccountId.From(Guid.CreateVersion7());
        public LedgerAccountId ChargebackHoldId { get; } = LedgerAccountId.From(Guid.CreateVersion7());
        public LedgerAccountId GoodwillExpenseId { get; } = LedgerAccountId.From(Guid.CreateVersion7());

        public LedgerAccountId GetVendorPayableId(Guid vendorId)
        {
            if (!_vendorPayables.TryGetValue(vendorId, out LedgerAccountId? id))
            {
                id = LedgerAccountId.From(Guid.CreateVersion7());
                _vendorPayables[vendorId] = id;
            }

            return id;
        }

        public Task<PlatformLedgerAccounts> GetCaptureAndRefundAccountsAsync(Currency currency, CancellationToken cancellationToken) =>
            Task.FromResult(new PlatformLedgerAccounts(PlatformCashId, EscrowId));

        public Task<SettlementLedgerAccounts> GetSettlementAccountsAsync(Guid vendorId, Currency currency, CancellationToken cancellationToken) =>
            Task.FromResult(new SettlementLedgerAccounts(EscrowId, CommissionRevenueId, GetVendorPayableId(vendorId)));

        public Task<DisputeLedgerAccounts> GetDisputeAccountsAsync(Guid vendorId, Currency currency, CancellationToken cancellationToken) =>
            Task.FromResult(new DisputeLedgerAccounts(PlatformCashId, GetVendorPayableId(vendorId), ChargebackHoldId, GoodwillExpenseId));
    }

    private sealed class FakeGateway : IPaymentProviderGateway
    {
        public string ProviderName => "paymob";
        public int CaptureCalls { get; private set; }
        public int RefundCalls { get; private set; }
        public int VoidCalls { get; private set; }

        public CaptureMode ResolveCaptureMode(PaymentMethod paymentMethod) =>
            paymentMethod == PaymentMethod.Card ? CaptureMode.AuthThenCapture : CaptureMode.CaptureAtCheckout;

        public Task<Result<ProviderInitiationResult>> InitiatePaymentAsync(ProviderInitiatePaymentRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<ProviderOperationResult>> CapturePaymentAsync(ProviderCapturePaymentRequest request, CancellationToken cancellationToken)
        {
            CaptureCalls++;
            return Task.FromResult(Result.Success(new ProviderOperationResult(request.ProviderReference, request.IdempotencyKey)));
        }

        public Task<Result<ProviderOperationResult>> VoidAuthorizationAsync(ProviderVoidPaymentRequest request, CancellationToken cancellationToken)
        {
            VoidCalls++;
            return Task.FromResult(Result.Success(new ProviderOperationResult(request.ProviderReference, request.IdempotencyKey)));
        }

        public Task<Result<ProviderOperationResult>> RefundPaymentAsync(ProviderRefundPaymentRequest request, CancellationToken cancellationToken)
        {
            RefundCalls++;
            return Task.FromResult(Result.Success(new ProviderOperationResult(request.ProviderReference, request.IdempotencyKey)));
        }
    }
}
