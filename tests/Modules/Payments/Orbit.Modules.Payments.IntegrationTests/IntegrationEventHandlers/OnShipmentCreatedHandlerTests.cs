using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.IntegrationEventHandlers;
using Orbit.Modules.Payments.Application.PaymentIntents;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.Domain.PaymentIntents.Events;
using Orbit.Modules.Payments.IntegrationTests.Fixtures;

namespace Orbit.Modules.Payments.IntegrationTests.IntegrationEventHandlers;

public sealed class OnShipmentCreatedHandlerTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task HandleAsync_WhenAuthThenCapture_CapturesViaGatewayAndPostsBuyerToEscrowLedgerEntry()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid shipmentId = Guid.CreateVersion7();

        PaymentIntent intent = CreateIntent(orderGroupId, buyerId, 25_000, PaymentMethod.Card, CaptureMode.AuthThenCapture, h.Clock);
        ProviderReference provRef = ProviderReference.Create("paymob", "tx-auth-ship-1").Value;
        Assert.True(intent.Authorize(provRef, h.Clock).IsSuccess);
        h.Intents.Seed(intent);
        h.Ordering.SeedSubOrder(subOrderId, orderGroupId, buyerId, storeId, "Packed", 25_000, "EGP");

        await h.Handler.HandleAsync(CreateContext(CreateEvent(shipmentId, subOrderId, storeId)), ct);

        Assert.Equal(PaymentStatus.Captured, intent.Status);
        Assert.Equal(25_000, intent.CapturedAmount.MinorUnits);
        Assert.Equal(1, h.Gateway.CaptureCalls);
        Assert.Equal($"shipment-capture:{shipmentId:N}", h.Gateway.LastIdempotencyKey);
        JournalEntry entry = Assert.Single(h.Journals.Entries);
        Assert.Equal("PaymentCapture", entry.ReferenceType);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == h.Accounts.PlatformCashId && l.Debit.MinorUnits == 25_000);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == h.Accounts.EscrowId && l.Credit.MinorUnits == 25_000);
        Assert.Contains(intent.DomainEvents, e => e is PaymentCapturedDomainEvent);
    }

    [Fact]
    public async Task HandleAsync_WhenMultiVendorSubOrdersShipSequentially_PartiallyCapturesThenCompletesCapture()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeA = Guid.CreateVersion7();
        Guid storeB = Guid.CreateVersion7();
        Guid subOrderA = Guid.CreateVersion7();
        Guid subOrderB = Guid.CreateVersion7();
        Guid shipmentA = Guid.CreateVersion7();
        Guid shipmentB = Guid.CreateVersion7();

        PaymentIntent intent = CreateIntent(orderGroupId, buyerId, 30_000, PaymentMethod.Card, CaptureMode.AuthThenCapture, h.Clock);
        Assert.True(intent.Authorize(ProviderReference.Create("paymob", "tx-auth-multi").Value, h.Clock).IsSuccess);
        h.Intents.Seed(intent);
        h.Ordering.SeedSubOrder(subOrderA, orderGroupId, buyerId, storeA, "Shipped", 12_000, "EGP");
        h.Ordering.SeedSubOrder(subOrderB, orderGroupId, buyerId, storeB, "Shipped", 18_000, "EGP");

        await h.Handler.HandleAsync(CreateContext(CreateEvent(shipmentA, subOrderA, storeA)), ct);

        Assert.Equal(PaymentStatus.PartiallyCaptured, intent.Status);
        Assert.Equal(12_000, intent.CapturedAmount.MinorUnits);
        Assert.Equal(1, h.Gateway.CaptureCalls);
        Assert.Single(h.Journals.Entries);

        await h.Handler.HandleAsync(CreateContext(CreateEvent(shipmentB, subOrderB, storeB)), ct);

        Assert.Equal(PaymentStatus.Captured, intent.Status);
        Assert.Equal(30_000, intent.CapturedAmount.MinorUnits);
        Assert.Equal(2, h.Gateway.CaptureCalls);
        Assert.Equal(2, h.Journals.Entries.Count);
        Assert.Equal(2, intent.DomainEvents.OfType<PaymentCapturedDomainEvent>().Count());
    }

    [Fact]
    public async Task HandleAsync_WhenPreCapturedAtCheckout_SkipsGatewayAndLedgerIdempotently()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();

        PaymentIntent intent = CreateIntent(orderGroupId, buyerId, 20_000, PaymentMethod.Meeza, CaptureMode.CaptureAtCheckout, h.Clock);
        ProviderReference provRef = ProviderReference.Create("paymob", "tx-meeza-cap").Value;
        Assert.True(intent.Capture(Money.FromMinorUnits(20_000, Currency.Egp).Value, provRef, h.Clock).IsSuccess);
        h.Intents.Seed(intent);
        h.Ordering.SeedSubOrder(subOrderId, orderGroupId, buyerId, storeId, "Shipped", 20_000, "EGP");

        await h.Handler.HandleAsync(CreateContext(CreateEvent(Guid.CreateVersion7(), subOrderId, storeId)), ct);

        Assert.Equal(PaymentStatus.Captured, intent.Status);
        Assert.Equal(20_000, intent.CapturedAmount.MinorUnits);
        Assert.Equal(0, h.Gateway.CaptureCalls);
        Assert.Empty(h.Journals.Entries);
    }

    [Fact]
    public async Task HandleAsync_WhenProviderGatewayFails_ThrowsRetryableExceptionWithoutMutatingIntent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();

        PaymentIntent intent = CreateIntent(orderGroupId, buyerId, 15_000, PaymentMethod.Card, CaptureMode.AuthThenCapture, h.Clock);
        Assert.True(intent.Authorize(ProviderReference.Create("paymob", "tx-auth-err").Value, h.Clock).IsSuccess);
        h.Intents.Seed(intent);
        h.Ordering.SeedSubOrder(subOrderId, orderGroupId, buyerId, storeId, "Shipped", 15_000, "EGP");
        h.Gateway.NextFailure = Error.Failure("Payments.GatewayTimeout", "Upstream timeout.");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            h.Handler.HandleAsync(CreateContext(CreateEvent(Guid.CreateVersion7(), subOrderId, storeId)), ct));

        Assert.Equal(PaymentStatus.Authorized, intent.Status);
        Assert.Equal(0, intent.CapturedAmount.MinorUnits);
        Assert.Empty(h.Journals.Entries);
    }

    [Fact]
    public async Task HandleAsync_WhenPayloadInvalidOrMissingSubOrderOrIntent_ThrowsNonRetryableIntegrationEventException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();

        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            h.Handler.HandleAsync(CreateContext(CreateEvent(Guid.Empty, Guid.Empty, Guid.CreateVersion7())), ct));

        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            h.Handler.HandleAsync(CreateContext(CreateEvent(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7())), ct));

        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        PaymentIntent failedIntent = CreateIntent(orderGroupId, buyerId, 10_000, PaymentMethod.Card, CaptureMode.AuthThenCapture, h.Clock);
        Assert.True(failedIntent.Fail("Declined", null, h.Clock).IsSuccess);
        h.Intents.Seed(failedIntent);
        h.Ordering.SeedSubOrder(subOrderId, orderGroupId, buyerId, storeId, "Packed", 10_000, "EGP");

        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            h.Handler.HandleAsync(CreateContext(CreateEvent(Guid.CreateVersion7(), subOrderId, storeId)), ct));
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

    private static ShipmentCreatedIntegrationEvent CreateEvent(
        Guid shipmentId,
        Guid subOrderId,
        Guid storeId) =>
        new(
            EventId: Guid.CreateVersion7(),
            OccurredAt: BaseNow,
            ShipmentId: shipmentId,
            SubOrderId: subOrderId,
            StoreId: storeId,
            CarrierCode: "bosta",
            TrackingNumber: "BOSTA-123456");

    private static ConsumeContext<ShipmentCreatedIntegrationEvent> CreateContext(ShipmentCreatedIntegrationEvent message) =>
        new(
            Message: message,
            EventId: message.EventId,
            EventType: FulfillmentEventTypes.ShipmentCreated,
            Version: 1,
            OccurredAt: message.OccurredAt,
            AggregateId: message.ShipmentId.ToString("D"),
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
            Ordering = new FakeOrderingApi();
            var poster = new PaymentLedgerPoster(Accounts, Journals, Clock);
            Handler = new OnShipmentCreatedHandler(
                Ordering,
                Intents,
                Gateway,
                poster,
                Clock,
                NullLogger<OnShipmentCreatedHandler>.Instance);
        }

        public MutableTimeProvider Clock { get; }

        public InMemoryPaymentIntentRepository Intents { get; }

        public InMemoryJournalEntryRepository Journals { get; }

        public FakePlatformLedgerAccountProvider Accounts { get; }

        public FakePaymentProviderGateway Gateway { get; }

        public FakeOrderingApi Ordering { get; }

        public OnShipmentCreatedHandler Handler { get; }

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
            string currencyCode)
        {
            _subOrders[subOrderId] = new SubOrderSummaryDto(
                subOrderId,
                orderGroupId,
                buyerId,
                storeId,
                status,
                totalMinorUnits,
                0,
                totalMinorUnits,
                currencyCode,
                new OrderAddressDto("Mona", "+201001234567", "14 Maadi St", null, "Cairo", "EG-C", "11728", "EG"),
                BaseNow,
                null,
                []);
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

        public int CaptureCalls { get; private set; }

        public string? LastIdempotencyKey { get; private set; }

        public CaptureMode ResolveCaptureMode(PaymentMethod paymentMethod) =>
            paymentMethod == PaymentMethod.Card ? CaptureMode.AuthThenCapture : CaptureMode.CaptureAtCheckout;

        public Task<Result<ProviderInitiationResult>> InitiatePaymentAsync(
            ProviderInitiatePaymentRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<ProviderOperationResult>> CapturePaymentAsync(
            ProviderCapturePaymentRequest request,
            CancellationToken cancellationToken)
        {
            CaptureCalls++;
            LastIdempotencyKey = request.IdempotencyKey;
            return NextFailure is not null
                ? Task.FromResult(Result.Failure<ProviderOperationResult>(NextFailure))
                : Task.FromResult(Result.Success(new ProviderOperationResult(request.ProviderReference, request.IdempotencyKey)));
        }

        public Task<Result<ProviderOperationResult>> VoidAuthorizationAsync(
            ProviderVoidPaymentRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<ProviderOperationResult>> RefundPaymentAsync(
            ProviderRefundPaymentRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
