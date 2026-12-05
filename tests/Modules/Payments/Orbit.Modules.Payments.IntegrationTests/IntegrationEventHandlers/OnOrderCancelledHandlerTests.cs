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

public sealed class OnOrderCancelledHandlerTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task HandleAsync_WhenAuthorizedUncapturedFullOrder_VoidsAuthorizationWithZeroLedgerEntries()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();

        PaymentIntent intent = CreateIntent(orderGroupId, buyerId, 25_000, PaymentMethod.Card, CaptureMode.AuthThenCapture, h.Clock);
        ProviderReference provRef = ProviderReference.Create("paymob", "tx-auth-1").Value;
        Assert.True(intent.Authorize(provRef, h.Clock).IsSuccess);
        h.Intents.Seed(intent);

        OrderCancelledIntegrationEvent evt = CreateEvent(subOrderId, orderGroupId, buyerId, 25_000, "Buyer cancelled");
        await h.Handler.HandleAsync(CreateContext(evt), ct);

        Assert.Equal(PaymentStatus.Voided, intent.Status);
        Assert.Equal(1, h.Gateway.VoidCalls);
        Assert.Equal(0, h.Gateway.RefundCalls);
        Assert.Equal($"order-cancel-void:{subOrderId:N}", h.Gateway.LastIdempotencyKey);
        Assert.Empty(h.Journals.Entries);
        Assert.Contains(intent.DomainEvents, e => e is PaymentVoidedDomainEvent);
    }

    [Fact]
    public async Task HandleAsync_WhenCapturedIntoEscrow_RefundsPartialAndFullSubOrdersAndPostsBalancedLedgerReversals()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid subOrder1 = Guid.CreateVersion7();
        Guid subOrder2 = Guid.CreateVersion7();

        PaymentIntent intent = CreateIntent(orderGroupId, buyerId, 30_000, PaymentMethod.Meeza, CaptureMode.CaptureAtCheckout, h.Clock);
        ProviderReference provRef = ProviderReference.Create("paymob", "tx-cap-1").Value;
        Assert.True(intent.Capture(Money.FromMinorUnits(30_000, Currency.Egp).Value, provRef, h.Clock).IsSuccess);
        h.Intents.Seed(intent);

        // Cancel first sub-order (100 EGP of 300 EGP) -> PartiallyRefunded + balanced Escrow reversal
        await h.Handler.HandleAsync(CreateContext(CreateEvent(subOrder1, orderGroupId, buyerId, 10_000, "Vendor A cancel")), ct);

        Assert.Equal(PaymentStatus.PartiallyRefunded, intent.Status);
        Assert.Equal(10_000, intent.RefundedAmount.MinorUnits);
        Assert.Equal(1, h.Gateway.RefundCalls);
        Assert.Equal(0, h.Gateway.VoidCalls);
        Assert.Equal($"order-cancel-refund:{subOrder1:N}", h.Gateway.LastIdempotencyKey);
        JournalEntry entry1 = Assert.Single(h.Journals.Entries);
        Assert.Equal("PaymentRefund", entry1.ReferenceType);
        Assert.Contains(entry1.Lines, l => l.LedgerAccountId == h.Accounts.EscrowId && l.Debit.MinorUnits == 10_000);
        Assert.Contains(entry1.Lines, l => l.LedgerAccountId == h.Accounts.PlatformCashId && l.Credit.MinorUnits == 10_000);

        // Cancel second sub-order (remaining 200 EGP) -> Refunded + second balanced reversal
        await h.Handler.HandleAsync(CreateContext(CreateEvent(subOrder2, orderGroupId, buyerId, 20_000, "Vendor B cancel")), ct);

        Assert.Equal(PaymentStatus.Refunded, intent.Status);
        Assert.Equal(30_000, intent.RefundedAmount.MinorUnits);
        Assert.Equal(2, h.Gateway.RefundCalls);
        Assert.Equal(2, h.Journals.Entries.Count);
        Assert.Equal(2, intent.DomainEvents.OfType<RefundIssuedDomainEvent>().Count());
    }

    [Fact]
    public async Task HandleAsync_WhenAuthThenCapturePartialCancel_DefersVoidToPreserveSiblingSubOrders()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();

        PaymentIntent intent = CreateIntent(orderGroupId, buyerId, 30_000, PaymentMethod.Card, CaptureMode.AuthThenCapture, h.Clock);
        ProviderReference provRef = ProviderReference.Create("paymob", "tx-auth-multi").Value;
        Assert.True(intent.Authorize(provRef, h.Clock).IsSuccess);
        h.Intents.Seed(intent);

        OrderCancelledIntegrationEvent partialEvt = CreateEvent(Guid.CreateVersion7(), orderGroupId, buyerId, 10_000, "Partial cancel");
        await h.Handler.HandleAsync(CreateContext(partialEvt), ct);

        Assert.Equal(PaymentStatus.Authorized, intent.Status);
        Assert.Equal(0, h.Gateway.VoidCalls);
        Assert.Equal(0, h.Gateway.RefundCalls);
        Assert.Empty(h.Journals.Entries);
    }

    [Fact]
    public async Task HandleAsync_WhenIntentAlreadyTerminal_IsIdempotentNoOp()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();

        PaymentIntent intent = CreateIntent(orderGroupId, buyerId, 15_000, PaymentMethod.Card, CaptureMode.AuthThenCapture, h.Clock);
        Assert.True(intent.Void("Already voided", h.Clock).IsSuccess);
        h.Intents.Seed(intent);

        await h.Handler.HandleAsync(CreateContext(CreateEvent(Guid.CreateVersion7(), orderGroupId, buyerId, 15_000, "Duplicate")), ct);

        Assert.Equal(PaymentStatus.Voided, intent.Status);
        Assert.Equal(0, h.Gateway.VoidCalls);
        Assert.Equal(0, h.Gateway.RefundCalls);
    }

    [Fact]
    public async Task HandleAsync_WhenProviderGatewayFails_ThrowsRetryableExceptionWithoutMutatingIntent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();

        PaymentIntent intent = CreateIntent(orderGroupId, buyerId, 20_000, PaymentMethod.Meeza, CaptureMode.CaptureAtCheckout, h.Clock);
        ProviderReference provRef = ProviderReference.Create("paymob", "tx-cap-fail").Value;
        Assert.True(intent.Capture(Money.FromMinorUnits(20_000, Currency.Egp).Value, provRef, h.Clock).IsSuccess);
        h.Intents.Seed(intent);
        h.Gateway.NextFailure = Error.Failure("Payments.GatewayTimeout", "Upstream timeout.");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            h.Handler.HandleAsync(CreateContext(CreateEvent(Guid.CreateVersion7(), orderGroupId, buyerId, 20_000, "Cancel")), ct));

        Assert.Equal(PaymentStatus.Captured, intent.Status);
        Assert.Equal(0, intent.RefundedAmount.MinorUnits);
        Assert.Empty(h.Journals.Entries);
    }

    [Fact]
    public async Task HandleAsync_WhenPayloadInvalidOrIntentMissing_ThrowsNonRetryableIntegrationEventException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();

        OrderCancelledIntegrationEvent emptyIds = CreateEvent(Guid.Empty, Guid.Empty, Guid.CreateVersion7(), 10_000, "Invalid");
        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            h.Handler.HandleAsync(CreateContext(emptyIds), ct));

        OrderCancelledIntegrationEvent missingIntent = CreateEvent(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), 10_000, "Missing");
        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            h.Handler.HandleAsync(CreateContext(missingIntent), ct));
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

    private static OrderCancelledIntegrationEvent CreateEvent(
        Guid subOrderId,
        Guid orderGroupId,
        Guid buyerId,
        long refundableMinorUnits,
        string reason) =>
        new(
            EventId: Guid.CreateVersion7(),
            OccurredAt: BaseNow,
            SubOrderId: subOrderId,
            OrderGroupId: orderGroupId,
            BuyerId: buyerId,
            StoreId: Guid.CreateVersion7(),
            RefundableMinorUnits: refundableMinorUnits,
            CurrencyCode: "EGP",
            Reason: reason);

    private static ConsumeContext<OrderCancelledIntegrationEvent> CreateContext(OrderCancelledIntegrationEvent message) =>
        new(
            Message: message,
            EventId: message.EventId,
            EventType: OrderingEventTypes.OrderCancelled,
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
            Handler = new OnOrderCancelledHandler(
                Intents,
                Gateway,
                poster,
                Clock,
                NullLogger<OnOrderCancelledHandler>.Instance);
        }

        public MutableTimeProvider Clock { get; }

        public InMemoryPaymentIntentRepository Intents { get; }

        public InMemoryJournalEntryRepository Journals { get; }

        public FakePlatformLedgerAccountProvider Accounts { get; }

        public FakePaymentProviderGateway Gateway { get; }

        public OnOrderCancelledHandler Handler { get; }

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
