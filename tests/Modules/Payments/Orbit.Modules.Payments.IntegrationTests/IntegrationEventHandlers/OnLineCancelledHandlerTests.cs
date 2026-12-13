using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.IntegrationEventHandlers;
using Orbit.Modules.Payments.Application.PaymentIntents;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.Domain.PaymentIntents.Events;
using Orbit.Modules.Payments.IntegrationTests.Fixtures;

namespace Orbit.Modules.Payments.IntegrationTests.IntegrationEventHandlers;

public sealed class OnLineCancelledHandlerTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task HandleAsync_WhenCapturedIntoEscrow_RefundsOnlyCancelledLineAndPostsBalancedLedgerReversal()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid lineId = Guid.CreateVersion7();

        // 3 lines (10_000 each) + 5_000 shipping = 35_000 captured into Escrow
        PaymentIntent intent = CreateIntent(orderGroupId, buyerId, 35_000, PaymentMethod.Meeza, CaptureMode.CaptureAtCheckout, h.Clock);
        ProviderReference provRef = ProviderReference.Create("paymob", "tx-cap-3lines").Value;
        Assert.True(intent.Capture(Money.FromMinorUnits(35_000, Currency.Egp).Value, provRef, h.Clock).IsSuccess);
        h.Intents.Seed(intent);

        await h.Handler.HandleAsync(CreateContext(CreateEvent(subOrderId, orderGroupId, lineId, 10_000, "Stock-out")), ct);

        Assert.Equal(PaymentStatus.PartiallyRefunded, intent.Status);
        Assert.Equal(10_000, intent.RefundedAmount.MinorUnits);
        Assert.Equal(25_000, intent.RemainingRefundableAmount.MinorUnits);
        Assert.Equal(1, h.Gateway.RefundCalls);
        Assert.Equal(0, h.Gateway.VoidCalls);
        Assert.Equal($"line-cancel-refund:{lineId:N}", h.Gateway.LastIdempotencyKey);

        JournalEntry entry = Assert.Single(h.Journals.Entries);
        Assert.Equal("PaymentRefund", entry.ReferenceType);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == h.Accounts.EscrowId && l.Debit.MinorUnits == 10_000);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == h.Accounts.PlatformCashId && l.Credit.MinorUnits == 10_000);
        Assert.Single(intent.DomainEvents.OfType<RefundIssuedDomainEvent>());
    }

    [Fact]
    public async Task HandleAsync_WhenAuthThenCapturePartialLineCancel_DefersVoidToPreserveRemainingLines()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();

        PaymentIntent intent = CreateIntent(orderGroupId, buyerId, 35_000, PaymentMethod.Card, CaptureMode.AuthThenCapture, h.Clock);
        ProviderReference provRef = ProviderReference.Create("paymob", "tx-auth-3lines").Value;
        Assert.True(intent.Authorize(provRef, h.Clock).IsSuccess);
        h.Intents.Seed(intent);

        await h.Handler.HandleAsync(CreateContext(CreateEvent(Guid.CreateVersion7(), orderGroupId, Guid.CreateVersion7(), 10_000, "Stock-out")), ct);

        Assert.Equal(PaymentStatus.Authorized, intent.Status);
        Assert.Equal(0, h.Gateway.VoidCalls);
        Assert.Equal(0, h.Gateway.RefundCalls);
        Assert.Empty(h.Journals.Entries);
    }

    [Fact]
    public async Task HandleAsync_WhenAuthThenCapturePartiallyCapturedBySiblingVendor_DefersWithoutRefundingSiblingCapture()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();

        // Store A (20_000) already shipped & captured; Store B (30_000) still Confirmed and cancels 1 line (10_000)
        PaymentIntent intent = CreateIntent(orderGroupId, buyerId, 50_000, PaymentMethod.Card, CaptureMode.AuthThenCapture, h.Clock);
        ProviderReference provRef = ProviderReference.Create("paymob", "tx-auth-multi").Value;
        Assert.True(intent.Authorize(provRef, h.Clock).IsSuccess);
        Assert.True(intent.Capture(Money.FromMinorUnits(20_000, Currency.Egp).Value, provRef, h.Clock).IsSuccess);
        Assert.Equal(PaymentStatus.PartiallyCaptured, intent.Status);
        h.Intents.Seed(intent);

        await h.Handler.HandleAsync(CreateContext(CreateEvent(Guid.CreateVersion7(), orderGroupId, Guid.CreateVersion7(), 10_000, "Store B stock-out")), ct);

        Assert.Equal(PaymentStatus.PartiallyCaptured, intent.Status);
        Assert.Equal(0, intent.RefundedAmount.MinorUnits);
        Assert.Equal(0, h.Gateway.VoidCalls);
        Assert.Equal(0, h.Gateway.RefundCalls);
        Assert.Empty(h.Journals.Entries);
    }

    [Fact]
    public async Task HandleAsync_WhenUncapturedSingleLineMatchesFullIntentAmount_VoidsAuthorization()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid lineId = Guid.CreateVersion7();

        PaymentIntent intent = CreateIntent(orderGroupId, buyerId, 10_000, PaymentMethod.Card, CaptureMode.AuthThenCapture, h.Clock);
        ProviderReference provRef = ProviderReference.Create("paymob", "tx-auth-single").Value;
        Assert.True(intent.Authorize(provRef, h.Clock).IsSuccess);
        h.Intents.Seed(intent);

        await h.Handler.HandleAsync(CreateContext(CreateEvent(Guid.CreateVersion7(), orderGroupId, lineId, 10_000, "Only line stock-out")), ct);

        Assert.Equal(PaymentStatus.Voided, intent.Status);
        Assert.Equal(1, h.Gateway.VoidCalls);
        Assert.Equal(0, h.Gateway.RefundCalls);
        Assert.Equal($"line-cancel-void:{lineId:N}", h.Gateway.LastIdempotencyKey);
        Assert.Empty(h.Journals.Entries);
        Assert.Contains(intent.DomainEvents, e => e is PaymentVoidedDomainEvent);
    }

    [Fact]
    public async Task HandleAsync_WhenTerminalOrZeroAmount_IsNoOp_AndProviderOrPayloadFailuresThrowExpectedExceptions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();

        // Invalid IDs -> NonRetryable
        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            h.Handler.HandleAsync(CreateContext(CreateEvent(Guid.Empty, Guid.Empty, Guid.Empty, 10_000, "Bad")), ct));

        // Missing intent -> NonRetryable
        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            h.Handler.HandleAsync(CreateContext(CreateEvent(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), 10_000, "Missing")), ct));

        // Zero amount -> no-op
        await h.Handler.HandleAsync(CreateContext(CreateEvent(Guid.CreateVersion7(), orderGroupId, Guid.CreateVersion7(), 0, "Free item")), ct);
        Assert.Equal(0, h.Gateway.RefundCalls);

        // Provider failure on captured refund -> retryable InvalidOperationException without mutating intent
        PaymentIntent captured = CreateIntent(orderGroupId, buyerId, 20_000, PaymentMethod.Meeza, CaptureMode.CaptureAtCheckout, h.Clock);
        Assert.True(captured.Capture(Money.FromMinorUnits(20_000, Currency.Egp).Value, ProviderReference.Create("paymob", "tx-fail").Value, h.Clock).IsSuccess);
        h.Intents.Seed(captured);
        h.Gateway.NextFailure = Error.Failure("Payments.GatewayTimeout", "Timeout");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            h.Handler.HandleAsync(CreateContext(CreateEvent(Guid.CreateVersion7(), orderGroupId, Guid.CreateVersion7(), 5_000, "Stock-out")), ct));
        Assert.Equal(PaymentStatus.Captured, captured.Status);
        Assert.Empty(h.Journals.Entries);
    }

    private static PaymentIntent CreateIntent(
        Guid orderGroupId,
        Guid buyerId,
        long minorUnits,
        PaymentMethod method,
        CaptureMode mode,
        TimeProvider clock) =>
        PaymentIntent.Create(
            orderGroupId,
            buyerId,
            Money.FromMinorUnits(minorUnits, Currency.Egp).Value,
            method,
            mode,
            $"idem-{orderGroupId:N}",
            clock).Value;

    private static LineCancelledIntegrationEvent CreateEvent(
        Guid subOrderId,
        Guid orderGroupId,
        Guid orderLineId,
        long lineNetMinorUnits,
        string reason) =>
        new(
            EventId: Guid.CreateVersion7(),
            OccurredAt: BaseNow,
            SubOrderId: subOrderId,
            OrderGroupId: orderGroupId,
            OrderLineId: orderLineId,
            StoreId: Guid.CreateVersion7(),
            SkuId: Guid.CreateVersion7(),
            Quantity: 1,
            LineNetMinorUnits: lineNetMinorUnits,
            CurrencyCode: "EGP",
            Reason: reason);

    private static ConsumeContext<LineCancelledIntegrationEvent> CreateContext(LineCancelledIntegrationEvent message) =>
        new(
            Message: message,
            EventId: message.EventId,
            EventType: OrderingEventTypes.LineCancelled,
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
            Accounts = new FakePlatformLedgerAccountProvider();
            Gateway = new FakePaymentProviderGateway();
            var poster = new PaymentLedgerPoster(Accounts, Journals, Clock);
            Handler = new OnLineCancelledHandler(
                Intents,
                Gateway,
                poster,
                Clock,
                NullLogger<OnLineCancelledHandler>.Instance);
        }

        public MutableTimeProvider Clock { get; }

        public InMemoryPaymentIntentRepository Intents { get; }

        public InMemoryJournalEntryRepository Journals { get; }

        public FakePlatformLedgerAccountProvider Accounts { get; }

        public FakePaymentProviderGateway Gateway { get; }

        public OnLineCancelledHandler Handler { get; }

        public void Dispose()
        {
        }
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

    private sealed class FakePlatformLedgerAccountProvider : IPlatformLedgerAccountProvider
    {
        public LedgerAccountId PlatformCashId { get; } = LedgerAccountId.From(Guid.CreateVersion7());

        public LedgerAccountId EscrowId { get; } = LedgerAccountId.From(Guid.CreateVersion7());

        public Task<PlatformLedgerAccounts> GetCaptureAndRefundAccountsAsync(
            Currency currency,
            CancellationToken cancellationToken) =>
            Task.FromResult(new PlatformLedgerAccounts(PlatformCashId, EscrowId));
    }

    private sealed class FakePaymentProviderGateway : IPaymentProviderGateway
    {
        public string ProviderName => "paymob";

        public Error? NextFailure { get; set; }

        public int VoidCalls { get; private set; }

        public int RefundCalls { get; private set; }

        public string? LastIdempotencyKey { get; private set; }

        public CaptureMode ResolveCaptureMode(PaymentMethod paymentMethod) =>
            paymentMethod == PaymentMethod.Card ? CaptureMode.AuthThenCapture : CaptureMode.CaptureAtCheckout;

        public Task<Result<ProviderInitiationResult>> InitiatePaymentAsync(
            ProviderInitiatePaymentRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<ProviderOperationResult>> CapturePaymentAsync(
            ProviderCapturePaymentRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<ProviderOperationResult>> VoidAuthorizationAsync(
            ProviderVoidPaymentRequest request,
            CancellationToken cancellationToken)
        {
            VoidCalls++;
            LastIdempotencyKey = request.IdempotencyKey;
            return NextFailure is not null
                ? Task.FromResult(Result.Failure<ProviderOperationResult>(NextFailure))
                : Task.FromResult(Result.Success(new ProviderOperationResult(request.ProviderReference, request.IdempotencyKey)));
        }

        public Task<Result<ProviderOperationResult>> RefundPaymentAsync(
            ProviderRefundPaymentRequest request,
            CancellationToken cancellationToken)
        {
            RefundCalls++;
            LastIdempotencyKey = request.IdempotencyKey;
            return NextFailure is not null
                ? Task.FromResult(Result.Failure<ProviderOperationResult>(NextFailure))
                : Task.FromResult(Result.Success(new ProviderOperationResult(request.ProviderReference, request.IdempotencyKey)));
        }
    }
}
