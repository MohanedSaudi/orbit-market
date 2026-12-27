using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.Disputes;
using Orbit.Modules.Payments.Application.Disputes.OpenChargeback;
using Orbit.Modules.Payments.Application.Disputes.SubmitEvidence;
using Orbit.Modules.Payments.Application.Disputes.SupportRefunds;
using Orbit.Modules.Payments.Application.PaymentIntents;
using Orbit.Modules.Payments.Application.PaymentIntents.ProcessProviderWebhook;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Domain.Disputes;
using Orbit.Modules.Payments.Domain.Disputes.Events;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.Domain.PaymentIntents.Events;
using Orbit.Modules.Payments.Infrastructure.Messaging;
using Orbit.Modules.Payments.Infrastructure.Providers;

namespace Orbit.Modules.Payments.IntegrationTests.Disputes;

public sealed class ChargebackAndSupportRefundHandlerTests
{
    private static readonly DateTimeOffset BaseUtc = new(2026, 12, 13, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task OpenChargeback_ValidNotification_PlacesVendorPayoutHoldForDisputedAmountAndMapsOutboxEvent()
    {
        TestClock clock = new(BaseUtc);
        Guid orderGroupId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();

        PaymentIntent intent = CreateCapturedIntent(orderGroupId, buyerId, 100_000, clock);
        InMemoryPaymentIntentRepo intentRepo = new(intent);
        InMemoryChargebackRepo chargebackRepo = new();
        InMemoryJournalRepo journalRepo = new();
        FakeDisputeAccountProvider accountProvider = new(clock);
        StubOrderingApi orderingApi = new(BuildSubOrder(subOrderId, orderGroupId, buyerId, vendorId, "Delivered", 100_000, BaseUtc.AddDays(5)));

        OpenChargebackCommandHandler handler = new(
            intentRepo,
            chargebackRepo,
            journalRepo,
            accountProvider,
            orderingApi,
            clock,
            NullLogger<OpenChargebackCommandHandler>.Instance);

        Result<OpenChargebackResponse> result = await handler.HandleAsync(
            new OpenChargebackCommand(
                intent.Id.Value,
                subOrderId,
                vendorId,
                "Paymob",
                "cb-paymob-9001",
                35_000,
                "EGP",
                "product_not_received",
                "Cardholder filed non-receipt chargeback",
                BaseUtc.AddDays(7)),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.WasDuplicate);
        Assert.Equal("Open", result.Value.Status);
        Assert.NotNull(result.Value.HoldJournalEntryId);

        // Verify exact disputed-amount double-entry vendor payout hold (DR VendorPayable / CR ChargebackHold)
        JournalEntry holdEntry = Assert.Single(journalRepo.Entries);
        Assert.Equal("ChargebackHold", holdEntry.ReferenceType);
        Assert.Equal(35_000, holdEntry.TotalDebits.MinorUnits);
        Assert.Equal(35_000, holdEntry.TotalCredits.MinorUnits);
        Assert.Contains(holdEntry.Lines, l => l.LedgerAccountId == accountProvider.VendorPayableId && l.DebitMinorUnits == 35_000);
        Assert.Contains(holdEntry.Lines, l => l.LedgerAccountId == accountProvider.ChargebackHoldId && l.CreditMinorUnits == 35_000);

        // Verify ChargebackOpenedDomainEvent maps cleanly to ChargebackOpenedIntegrationEvent for Ordering flag
        Chargeback stored = Assert.Single(chargebackRepo.Items);
        ChargebackOpenedDomainEvent domainEvent = Assert.Single(stored.DomainEvents.OfType<ChargebackOpenedDomainEvent>());
        PaymentsOutboxEventMapper mapper = new();
        OutboxEventDescriptor? descriptor = mapper.Map(domainEvent);
        Assert.NotNull(descriptor);
        Assert.Equal(PaymentsEventTypes.ChargebackOpened, descriptor.EventType);
        ChargebackOpenedIntegrationEvent integrationEvent = Assert.IsType<ChargebackOpenedIntegrationEvent>(descriptor.Payload);
        Assert.Equal(subOrderId, integrationEvent.SubOrderId);
        Assert.Equal(vendorId, integrationEvent.VendorId);
        Assert.Equal(35_000, integrationEvent.DisputedAmountMinorUnits);

        // Duplicate provider dispute id is idempotent and does not post a second hold
        Result<OpenChargebackResponse> duplicate = await handler.HandleAsync(
            new OpenChargebackCommand(
                intent.Id.Value,
                subOrderId,
                vendorId,
                "paymob",
                "cb-paymob-9001",
                35_000,
                "EGP",
                "product_not_received",
                "Duplicate notification",
                BaseUtc.AddDays(7)),
            CancellationToken.None);

        Assert.True(duplicate.IsSuccess);
        Assert.True(duplicate.Value.WasDuplicate);
        Assert.Equal(result.Value.ChargebackId, duplicate.Value.ChargebackId);
        Assert.Single(journalRepo.Entries);
    }

    [Fact]
    public async Task SubmitEvidence_AndChargebackWebhook_WorkEndToEnd()
    {
        TestClock clock = new(BaseUtc);
        Guid orderGroupId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();

        PaymentIntent intent = CreateCapturedIntent(orderGroupId, buyerId, 80_000, clock);
        InMemoryPaymentIntentRepo intentRepo = new(intent);
        InMemoryChargebackRepo chargebackRepo = new();
        InMemoryJournalRepo journalRepo = new();
        FakeDisputeAccountProvider accountProvider = new(clock);
        StubOrderingApi orderingApi = new(BuildSubOrder(subOrderId, orderGroupId, buyerId, vendorId, "Delivered", 80_000, BaseUtc.AddDays(5)));

        OpenChargebackCommandHandler openHandler = new(
            intentRepo,
            chargebackRepo,
            journalRepo,
            accountProvider,
            orderingApi,
            clock,
            NullLogger<OpenChargebackCommandHandler>.Instance);

        string webhookJson = $$"""
            {
              "event_id": "evt-cb-001",
              "type": "chargeback",
              "occurred_at": "2026-12-13T14:00:00Z",
              "obj": {
                "id": "disp-webhook-42",
                "special_reference": "{{intent.Id.Value:D}}",
                "amount_cents": 25000,
                "currency": "EGP",
                "failure_reason": "Unauthorized transaction reported",
                "sub_order_id": "{{subOrderId:D}}",
                "vendor_id": "{{vendorId:D}}",
                "reason_code": "fraudulent",
                "evidence_due_at": "2026-12-20T14:00:00Z"
              }
            }
            """;

        Result<VerifiedProviderWebhook> parsed = ProviderModelMapper.ParseWebhook(webhookJson, BaseUtc);
        Assert.True(parsed.IsSuccess);
        Assert.Equal(ProviderWebhookEventType.ChargebackOpened, parsed.Value.EventType);

        ProcessProviderWebhookCommandHandler webhookHandler = new(
            new AlwaysAcquireWebhookInbox(),
            intentRepo,
            new PaymentLedgerPoster(accountProvider, journalRepo, clock),
            () => openHandler,
            clock,
            NullLogger<ProcessProviderWebhookCommandHandler>.Instance);

        Result<ProcessProviderWebhookResult> webhookResult = await webhookHandler.HandleAsync(
            new ProcessProviderWebhookCommand(parsed.Value, webhookJson),
            CancellationToken.None);

        Assert.True(webhookResult.IsSuccess);
        Chargeback opened = Assert.Single(chargebackRepo.Items);
        Assert.Equal(25_000, opened.DisputedAmount.MinorUnits);

        SubmitEvidenceCommandHandler submitHandler = new(
            chargebackRepo,
            clock,
            NullLogger<SubmitEvidenceCommandHandler>.Instance);

        Result<SubmitEvidenceResponse> evidenceResult = await submitHandler.HandleAsync(
            new SubmitEvidenceCommand(
                opened.Id.Value,
                "delivery_proof",
                "Signed courier proof of delivery with OTP verification",
                "https://cdn.orbit.example/pod-42.pdf",
                Guid.CreateVersion7()),
            CancellationToken.None);

        Assert.True(evidenceResult.IsSuccess);
        Assert.Equal("EvidenceSubmitted", evidenceResult.Value.ChargebackStatus);
        Assert.Single(opened.Evidences);
    }

    [Fact]
    public async Task RequestSupportRefund_WhenOrderNotDelivered_RejectsWithUseCancelFlow()
    {
        TestClock clock = new(BaseUtc);
        Guid orderGroupId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();

        PaymentIntent intent = CreateCapturedIntent(orderGroupId, buyerId, 40_000, clock);
        StubGateway gateway = new();
        InMemoryJournalRepo journalRepo = new();
        InMemorySupportRefundRepo supportRepo = new();
        FakeDisputeAccountProvider accountProvider = new(clock);

        RequestSupportRefundCommandHandler handler = new(
            new StubOrderingApi(BuildSubOrder(subOrderId, orderGroupId, buyerId, vendorId, "Packed", 40_000, null)),
            new InMemoryPaymentIntentRepo(intent),
            supportRepo,
            new SupportRefundExecutor(gateway, accountProvider, journalRepo, clock),
            Options.Create(new DisputeOptions { DefaultAgentRefundLimitMinorUnits = 50_000 }),
            clock,
            NullLogger<RequestSupportRefundCommandHandler>.Instance);

        Result<SupportRefundRequestDto> result = await handler.HandleAsync(
            new RequestSupportRefundCommand(subOrderId, 10_000, "EGP", "Buyer wants refund before shipping", Guid.CreateVersion7(), "Support"),
            CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(DisputeErrors.UseCancelFlow, result.Error);
        Assert.Empty(gateway.RefundCalls);
        Assert.Empty(journalRepo.Entries);
    }

    [Fact]
    public async Task RequestSupportRefund_WithinAgentLimit_AutoApprovesDebitsVendorAndEmitsRefundIssued()
    {
        TestClock clock = new(BaseUtc);
        Guid orderGroupId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();
        Guid agentId = Guid.CreateVersion7();

        PaymentIntent intent = CreateCapturedIntent(orderGroupId, buyerId, 60_000, clock);
        StubGateway gateway = new();
        InMemoryJournalRepo journalRepo = new();
        InMemorySupportRefundRepo supportRepo = new();
        FakeDisputeAccountProvider accountProvider = new(clock);

        RequestSupportRefundCommandHandler handler = new(
            new StubOrderingApi(BuildSubOrder(subOrderId, orderGroupId, buyerId, vendorId, "Delivered", 60_000, BaseUtc.AddDays(10))),
            new InMemoryPaymentIntentRepo(intent),
            supportRepo,
            new SupportRefundExecutor(gateway, accountProvider, journalRepo, clock),
            Options.Create(new DisputeOptions { DefaultAgentRefundLimitMinorUnits = 50_000 }),
            clock,
            NullLogger<RequestSupportRefundCommandHandler>.Instance);

        Result<SupportRefundRequestDto> result = await handler.HandleAsync(
            new RequestSupportRefundCommand(subOrderId, 20_000, "EGP", "Missing charging cable", agentId, "Support"),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("Completed", result.Value.Status);
        Assert.Equal("VendorBalance", result.Value.FundingSource);
        Assert.Equal(3, result.Value.AuditEntries.Count); // Requested, AutoApproved, RefundExecuted

        Assert.Single(gateway.RefundCalls);
        Assert.Single(intent.DomainEvents.OfType<RefundIssuedDomainEvent>());

        JournalEntry entry = Assert.Single(journalRepo.Entries);
        Assert.Equal("SupportRefund", entry.ReferenceType);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == accountProvider.EscrowId && l.DebitMinorUnits == 20_000);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == accountProvider.PlatformCashId && l.CreditMinorUnits == 20_000);
    }

    [Fact]
    public async Task RequestSupportRefund_OverAgentLimit_RequiresDistinctSeniorApprovalBeforeDebitingVendor()
    {
        TestClock clock = new(BaseUtc);
        Guid orderGroupId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();
        Guid agentId = Guid.CreateVersion7();
        Guid seniorId = Guid.CreateVersion7();

        PaymentIntent intent = CreateCapturedIntent(orderGroupId, buyerId, 120_000, clock);
        InMemoryPaymentIntentRepo intentRepo = new(intent);
        StubGateway gateway = new();
        InMemoryJournalRepo journalRepo = new();
        InMemorySupportRefundRepo supportRepo = new();
        FakeDisputeAccountProvider accountProvider = new(clock);
        SupportRefundExecutor executor = new(gateway, accountProvider, journalRepo, clock);

        RequestSupportRefundCommandHandler requestHandler = new(
            new StubOrderingApi(BuildSubOrder(subOrderId, orderGroupId, buyerId, vendorId, "Delivered", 120_000, BaseUtc.AddDays(6))),
            intentRepo,
            supportRepo,
            executor,
            Options.Create(new DisputeOptions { DefaultAgentRefundLimitMinorUnits = 50_000 }),
            clock,
            NullLogger<RequestSupportRefundCommandHandler>.Instance);

        Result<SupportRefundRequestDto> opened = await requestHandler.HandleAsync(
            new RequestSupportRefundCommand(subOrderId, 85_000, "EGP", "High-value damaged appliance", agentId, "Support"),
            CancellationToken.None);

        Assert.True(opened.IsSuccess);
        Assert.Equal("PendingSeniorApproval", opened.Value.Status);
        Assert.Equal("VendorBalance", opened.Value.FundingSource);
        Assert.Empty(gateway.RefundCalls);
        Assert.Empty(journalRepo.Entries);

        DecideSupportRefundCommandHandler decideHandler = new(
            supportRepo,
            intentRepo,
            executor,
            clock,
            NullLogger<DecideSupportRefundCommandHandler>.Instance);

        // Self-approval forbidden
        Result<SupportRefundRequestDto> selfAttempt = await decideHandler.HandleAsync(
            new DecideSupportRefundCommand(opened.Value.SupportRefundRequestId, true, "Self approve", agentId, "SeniorSupport"),
            CancellationToken.None);
        Assert.True(selfAttempt.IsFailure);
        Assert.Equal(DisputeErrors.SelfApprovalForbidden, selfAttempt.Error);

        // Distinct SeniorSupport approval executes refund and debits vendor balance
        Result<SupportRefundRequestDto> approved = await decideHandler.HandleAsync(
            new DecideSupportRefundCommand(opened.Value.SupportRefundRequestId, true, "Approved after photo verification", seniorId, "SeniorSupport"),
            CancellationToken.None);

        Assert.True(approved.IsSuccess);
        Assert.Equal("Completed", approved.Value.Status);
        Assert.Equal(4, approved.Value.AuditEntries.Count);
        Assert.Single(gateway.RefundCalls);

        JournalEntry entry = Assert.Single(journalRepo.Entries);
        Assert.Equal("SupportRefund", entry.ReferenceType);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == accountProvider.EscrowId && l.DebitMinorUnits == 85_000);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == accountProvider.PlatformCashId && l.CreditMinorUnits == 85_000);
    }

    [Fact]
    public async Task SupportRefundExecutor_WhenSubOrderAlreadySettled_DebitsVendorPayable()
    {
        TestClock clock = new(BaseUtc);
        Guid orderGroupId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();
        Guid agentId = Guid.CreateVersion7();

        PaymentIntent intent = CreateCapturedIntent(orderGroupId, buyerId, 60_000, clock);
        StubGateway gateway = new();
        InMemoryJournalRepo journalRepo = new();
        FakeDisputeAccountProvider accountProvider = new(clock);

        // Seed existing escrow release entry for this sub-order so it is already settled.
        JournalEntry settled = JournalEntry.PostEscrowRelease(
            subOrderId,
            vendorId,
            accountProvider.EscrowId,
            accountProvider.VendorPayableId,
            Money.FromMinorUnits(54_000, Currency.Egp).Value,
            $"escrow-release:{subOrderId:N}",
            "Settled sub-order",
            clock).Value;
        await journalRepo.AddAsync(settled, CancellationToken.None);

        SupportRefundRequest refundRequest = SupportRefundRequest.Open(
            intent.Id,
            orderGroupId,
            subOrderId,
            buyerId,
            vendorId,
            Money.FromMinorUnits(15_000, Currency.Egp).Value,
            Money.FromMinorUnits(50_000, Currency.Egp).Value,
            SupportRefundOrderEligibility.DeliveredWindowOpen,
            "Post-settlement vendor-funded refund",
            agentId,
            "Support",
            clock).Value;

        SupportRefundExecutor executor = new(gateway, accountProvider, journalRepo, clock, accountProvider);
        Result exec = await executor.ExecuteAsync(refundRequest, intent, agentId, "Support", CancellationToken.None);
        Assert.True(exec.IsSuccess);

        JournalEntry entry = Assert.Single(journalRepo.Entries, e => e.ReferenceType == "SupportRefund");
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == accountProvider.VendorPayableId && l.DebitMinorUnits == 15_000);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == accountProvider.PlatformCashId && l.CreditMinorUnits == 15_000);
    }

    [Fact]
    public async Task RequestSupportRefund_PostWindowGoodwill_EscalatesToFinanceAndPostsToPlatformExpense()
    {
        TestClock clock = new(BaseUtc);
        Guid orderGroupId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();
        Guid agentId = Guid.CreateVersion7();
        Guid financeId = Guid.CreateVersion7();

        PaymentIntent intent = CreateCapturedIntent(orderGroupId, buyerId, 50_000, clock);
        InMemoryPaymentIntentRepo intentRepo = new(intent);
        StubGateway gateway = new();
        InMemoryJournalRepo journalRepo = new();
        InMemorySupportRefundRepo supportRepo = new();
        FakeDisputeAccountProvider accountProvider = new(clock);
        SupportRefundExecutor executor = new(gateway, accountProvider, journalRepo, clock);

        RequestSupportRefundCommandHandler requestHandler = new(
            new StubOrderingApi(BuildSubOrder(subOrderId, orderGroupId, buyerId, vendorId, "Completed", 50_000, BaseUtc.AddDays(-2))),
            intentRepo,
            supportRepo,
            executor,
            Options.Create(new DisputeOptions { DefaultAgentRefundLimitMinorUnits = 50_000 }),
            clock,
            NullLogger<RequestSupportRefundCommandHandler>.Instance);

        Result<SupportRefundRequestDto> opened = await requestHandler.HandleAsync(
            new RequestSupportRefundCommand(subOrderId, 15_000, "EGP", "Post-window goodwill retention refund", agentId, "Support"),
            CancellationToken.None);

        Assert.True(opened.IsSuccess);
        Assert.Equal("PendingFinanceApproval", opened.Value.Status);
        Assert.Equal("PlatformGoodwillExpense", opened.Value.FundingSource);
        Assert.Empty(gateway.RefundCalls);
        Assert.Empty(journalRepo.Entries);

        DecideSupportRefundCommandHandler decideHandler = new(
            supportRepo,
            intentRepo,
            executor,
            clock,
            NullLogger<DecideSupportRefundCommandHandler>.Instance);

        // SeniorSupport cannot approve Finance goodwill escalation
        Result<SupportRefundRequestDto> seniorAttempt = await decideHandler.HandleAsync(
            new DecideSupportRefundCommand(opened.Value.SupportRefundRequestId, true, "Senior trying finance step", Guid.CreateVersion7(), "SeniorSupport"),
            CancellationToken.None);
        Assert.True(seniorAttempt.IsFailure);
        Assert.Equal(DisputeErrors.InsufficientApprovalRole, seniorAttempt.Error);

        // Finance approves -> posts DR GoodwillExpense / CR PlatformCash (vendor payable untouched)
        Result<SupportRefundRequestDto> approved = await decideHandler.HandleAsync(
            new DecideSupportRefundCommand(opened.Value.SupportRefundRequestId, true, "Approved from goodwill expense budget", financeId, "Finance"),
            CancellationToken.None);

        Assert.True(approved.IsSuccess);
        Assert.Equal("Completed", approved.Value.Status);
        Assert.Equal("PlatformGoodwillExpense", approved.Value.FundingSource);
        Assert.Equal(4, approved.Value.AuditEntries.Count);
        Assert.Equal("EscalatedToFinance", approved.Value.AuditEntries[1].Action);
        Assert.Equal("ApprovedByFinance", approved.Value.AuditEntries[2].Action);
        Assert.Equal("RefundExecuted", approved.Value.AuditEntries[3].Action);

        JournalEntry entry = Assert.Single(journalRepo.Entries);
        Assert.Equal("GoodwillRefund", entry.ReferenceType);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == accountProvider.GoodwillExpenseId && l.DebitMinorUnits == 15_000);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == accountProvider.PlatformCashId && l.CreditMinorUnits == 15_000);
        Assert.DoesNotContain(entry.Lines, l => l.LedgerAccountId == accountProvider.VendorPayableId);
        Assert.Single(intent.DomainEvents.OfType<RefundIssuedDomainEvent>());
    }

    private static PaymentIntent CreateCapturedIntent(Guid orderGroupId, Guid buyerId, long amountMinorUnits, TimeProvider clock)
    {
        Money amount = Money.FromMinorUnits(amountMinorUnits, Currency.Egp).Value;
        PaymentIntent intent = PaymentIntent.Create(
            orderGroupId,
            buyerId,
            amount,
            PaymentMethod.Card,
            CaptureMode.CaptureAtCheckout,
            $"pi-{orderGroupId:N}",
            clock).Value;
        intent.Capture(amount, ProviderReference.Create("Paymob", $"tx-{orderGroupId:N}").Value, clock);
        intent.ClearDomainEvents();
        return intent;
    }

    private static SubOrderSummaryDto BuildSubOrder(
        Guid subOrderId,
        Guid orderGroupId,
        Guid buyerId,
        Guid vendorId,
        string status,
        long totalMinorUnits,
        DateTimeOffset? returnWindowClosesAt) =>
        new(
            subOrderId,
            orderGroupId,
            buyerId,
            vendorId,
            status,
            SubtotalMinorUnits: totalMinorUnits,
            ShippingFeeMinorUnits: 0,
            TotalMinorUnits: totalMinorUnits,
            CurrencyCode: "EGP",
            ShippingAddress: new OrderAddressDto("Buyer", "+201000000000", "1 Nile St", null, "Cairo", "EG-C", null, "EG"),
            PlacedAt: BaseUtc.AddDays(-5),
            ReturnWindowClosesAt: returnWindowClosesAt,
            Lines: []);

    private sealed class TestClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class InMemoryPaymentIntentRepo(PaymentIntent intent) : IPaymentIntentRepository
    {
        public Task<PaymentIntent?> GetByIdAsync(PaymentIntentId id, CancellationToken cancellationToken) =>
            Task.FromResult<PaymentIntent?>(intent.Id == id ? intent : null);

        public Task<PaymentIntent?> GetByOrderGroupIdAsync(Guid orderGroupId, CancellationToken cancellationToken) =>
            Task.FromResult<PaymentIntent?>(intent.OrderGroupId == orderGroupId ? intent : null);

        public Task<PaymentIntent?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult<PaymentIntent?>(intent.IdempotencyKey == idempotencyKey ? intent : null);

        public Task AddAsync(PaymentIntent paymentIntent, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class InMemoryChargebackRepo : IChargebackRepository
    {
        public List<Chargeback> Items { get; } = [];

        public Task<Chargeback?> GetByIdAsync(ChargebackId id, CancellationToken cancellationToken) =>
            Task.FromResult(Items.SingleOrDefault(x => x.Id == id));

        public Task<Chargeback?> GetByProviderDisputeAsync(string providerName, string providerDisputeId, CancellationToken cancellationToken) =>
            Task.FromResult(Items.SingleOrDefault(x =>
                string.Equals(x.ProviderDisputeReference.ProviderName, providerName.Trim(), StringComparison.OrdinalIgnoreCase)
                && string.Equals(x.ProviderDisputeReference.TransactionId, providerDisputeId.Trim(), StringComparison.Ordinal)));

        public Task<IReadOnlyList<Chargeback>> GetByPaymentIntentIdAsync(PaymentIntentId paymentIntentId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Chargeback>>([.. Items.Where(x => x.PaymentIntentId == paymentIntentId)]);

        public Task AddAsync(Chargeback chargeback, CancellationToken cancellationToken)
        {
            Items.Add(chargeback);
            return Task.CompletedTask;
        }
    }

    private sealed class InMemorySupportRefundRepo : ISupportRefundRequestRepository
    {
        public List<SupportRefundRequest> Items { get; } = [];

        public Task<SupportRefundRequest?> GetByIdAsync(SupportRefundRequestId id, CancellationToken cancellationToken) =>
            Task.FromResult(Items.SingleOrDefault(x => x.Id == id));

        public Task AddAsync(SupportRefundRequest request, CancellationToken cancellationToken)
        {
            Items.Add(request);
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryJournalRepo : IJournalEntryRepository
    {
        public List<JournalEntry> Entries { get; } = [];

        public Task<JournalEntry?> GetByIdAsync(JournalEntryId id, CancellationToken cancellationToken) =>
            Task.FromResult(Entries.SingleOrDefault(x => x.Id == id));

        public Task<JournalEntry?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(Entries.SingleOrDefault(x => x.IdempotencyKey == idempotencyKey));

        public Task<bool> ExistsReversalForAsync(JournalEntryId reversedEntryId, CancellationToken cancellationToken) =>
            Task.FromResult(Entries.Any(x => x.ReversedEntryId == reversedEntryId));

        public Task AddAsync(JournalEntry entry, CancellationToken cancellationToken)
        {
            Entries.Add(entry);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeDisputeAccountProvider(TimeProvider clock) : IDisputeLedgerAccountProvider, IPlatformLedgerAccountProvider
    {
        public LedgerAccountId PlatformCashId { get; } = LedgerAccountId.New(clock);
        public LedgerAccountId EscrowId { get; } = LedgerAccountId.New(clock);
        public LedgerAccountId VendorPayableId { get; } = LedgerAccountId.New(clock);
        public LedgerAccountId ChargebackHoldId { get; } = LedgerAccountId.New(clock);
        public LedgerAccountId GoodwillExpenseId { get; } = LedgerAccountId.New(clock);

        public Task<DisputeLedgerAccounts> GetDisputeAccountsAsync(Guid vendorId, Currency currency, CancellationToken cancellationToken) =>
            Task.FromResult(new DisputeLedgerAccounts(PlatformCashId, VendorPayableId, ChargebackHoldId, GoodwillExpenseId));

        public Task<PlatformLedgerAccounts> GetCaptureAndRefundAccountsAsync(Currency currency, CancellationToken cancellationToken) =>
            Task.FromResult(new PlatformLedgerAccounts(PlatformCashId, EscrowId));
    }

    private sealed class StubOrderingApi(SubOrderSummaryDto subOrder) : IOrderingApi
    {
        public Task<SubOrderSummaryDto?> GetSubOrderSummaryAsync(Guid subOrderId, CancellationToken cancellationToken) =>
            Task.FromResult<SubOrderSummaryDto?>(subOrder.SubOrderId == subOrderId ? subOrder : null);

        public Task<bool> HasBuyerDeliveredSkuAsync(Guid buyerId, Guid skuId, CancellationToken cancellationToken) =>
            Task.FromResult(false);
    }

    private sealed class AlwaysAcquireWebhookInbox : IProviderWebhookInbox
    {
        public Task<WebhookInboxAcquireOutcome> TryAcquireAsync(
            VerifiedProviderWebhook webhook,
            string rawPayload,
            CancellationToken cancellationToken) =>
            Task.FromResult(WebhookInboxAcquireOutcome.Acquired);
    }

    private sealed class StubGateway : IPaymentProviderGateway
    {
        public string ProviderName => "paymob";

        public List<ProviderRefundPaymentRequest> RefundCalls { get; } = [];

        public CaptureMode ResolveCaptureMode(PaymentMethod paymentMethod) => CaptureMode.CaptureAtCheckout;

        public Task<Result<ProviderInitiationResult>> InitiatePaymentAsync(ProviderInitiatePaymentRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<ProviderOperationResult>> CapturePaymentAsync(ProviderCapturePaymentRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<ProviderOperationResult>> VoidAuthorizationAsync(ProviderVoidPaymentRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<ProviderOperationResult>> RefundPaymentAsync(ProviderRefundPaymentRequest request, CancellationToken cancellationToken)
        {
            RefundCalls.Add(request);
            return Task.FromResult(Result.Success(new ProviderOperationResult(
                ProviderReference.Create("Paymob", $"ref-{request.IdempotencyKey}").Value,
                request.IdempotencyKey)));
        }
    }
}
