using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Application.Checkout;
using Orbit.Modules.Ordering.Application.Checkout.GetCheckoutStatus;
using Orbit.Modules.Ordering.Application.Checkout.StartCheckout;
using Orbit.Modules.Ordering.Application.IntegrationEventHandlers;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Checkout.Events;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Ordering.Application.Tests;

public sealed class CheckoutSagaHandlerTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private static readonly StartCheckoutAddressInput CairoAddress = new(
        "Mona Hassan",
        "+201001234567",
        "14 Maadi Street",
        "Apt 5",
        "Cairo",
        "EG-C",
        "11728",
        "EG");

    [Fact]
    public async Task StartCheckout_MultiVendorCart_PricesReservesInitiatesPaymentAndReturns3DsToken()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var harness = new CheckoutTestHarness(BaseTime);
        Guid buyerId = Guid.CreateVersion7();
        Guid storeA = Guid.CreateVersion7();
        Guid storeB = Guid.CreateVersion7();
        Guid skuA = Guid.CreateVersion7();
        Guid skuB = Guid.CreateVersion7();

        harness.SeedMultiVendorCart(buyerId, storeA, skuA, 2, storeB, skuB, 1);

        Result<StartCheckoutResponse> result = await harness.StartCheckoutHandler.HandleAsync(
            new StartCheckoutCommand(buyerId, EmailVerifiedClaim: true, "idem-001", "Card", CairoAddress),
            ct);

        Assert.True(result.IsSuccess);
        Assert.Equal("PaymentInitiated", result.Value.Step);
        Assert.Equal(45_000, result.Value.GrandTotalMinorUnits);
        Assert.Equal("EGP", result.Value.CurrencyCode);
        Assert.Equal("3ds-client-token", result.Value.ClientToken);
        Assert.Equal("https://paymob.test/3ds", result.Value.RedirectUrl);
        Assert.Equal("AuthThenCapture", result.Value.CaptureMode);
        Assert.Equal(0, harness.IdentityGateway.CallCount);
        Assert.Equal(["PriceCart", "ReserveStock", "InitiatePayment"], harness.CallSequence);

        OrderGroup persisted = Assert.Single(harness.OrderGroups.Items);
        Assert.Equal(CheckoutStep.PaymentInitiated, persisted.Step);
        Assert.NotNull(persisted.PricingSnapshot);
        Assert.Equal(2, persisted.PricingSnapshot.Lines.Count);
        Assert.Single(persisted.ReservationIds);
        Assert.Equal(result.Value.PaymentIntentId, persisted.PaymentIntentId);
        Assert.Contains(persisted.DomainEvents, e => e is CheckoutStartedDomainEvent);
    }

    [Fact]
    public async Task StartCheckout_EmailNotVerified_FallsBackToIdentityGatewayAndReturnsForbidden()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var harness = new CheckoutTestHarness(BaseTime);
        Guid buyerId = Guid.CreateVersion7();
        harness.IdentityGateway.IsVerified = false;
        harness.SeedMultiVendorCart(buyerId, Guid.CreateVersion7(), Guid.CreateVersion7(), 1, Guid.CreateVersion7(), Guid.CreateVersion7(), 1);

        Result<StartCheckoutResponse> result = await harness.StartCheckoutHandler.HandleAsync(
            new StartCheckoutCommand(buyerId, EmailVerifiedClaim: false, "idem-unverified", "Card", CairoAddress),
            ct);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Forbidden, result.Error.Type);
        Assert.Equal(CheckoutErrors.EmailNotVerified.Code, result.Error.Code);
        Assert.Equal(1, harness.IdentityGateway.CallCount);
        Assert.Empty(harness.CallSequence);
        Assert.Empty(harness.OrderGroups.Items);
    }

    [Fact]
    public async Task StartCheckout_MissingEmailVerifiedClaim_FallsBackToIdentityGatewayAndSucceedsWhenVerified()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var harness = new CheckoutTestHarness(BaseTime);
        Guid buyerId = Guid.CreateVersion7();
        harness.IdentityGateway.IsVerified = true;
        harness.SeedMultiVendorCart(buyerId, Guid.CreateVersion7(), Guid.CreateVersion7(), 1, Guid.CreateVersion7(), Guid.CreateVersion7(), 1);

        Result<StartCheckoutResponse> result = await harness.StartCheckoutHandler.HandleAsync(
            new StartCheckoutCommand(buyerId, EmailVerifiedClaim: null, "idem-fallback-ok", "Card", CairoAddress),
            ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, harness.IdentityGateway.CallCount);
    }

    [Fact]
    public async Task StartCheckout_WhenInitiatePaymentFails_ReleasesStockReservationImmediately()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var harness = new CheckoutTestHarness(BaseTime);
        Guid buyerId = Guid.CreateVersion7();
        harness.SeedMultiVendorCart(buyerId, Guid.CreateVersion7(), Guid.CreateVersion7(), 1, Guid.CreateVersion7(), Guid.CreateVersion7(), 1);
        harness.PaymentsGateway.InitiateFailure = Error.Failure("Payments.ProviderError", "Paymob declined init.");

        Result<StartCheckoutResponse> result = await harness.StartCheckoutHandler.HandleAsync(
            new StartCheckoutCommand(buyerId, EmailVerifiedClaim: true, "idem-pay-fail", "Card", CairoAddress),
            ct);

        Assert.True(result.IsFailure);
        Assert.Equal("Payments.ProviderError", result.Error.Code);
        Assert.Single(harness.InventoryGateway.ReleasedReservationIds);
        Assert.Equal(harness.InventoryGateway.LastReservedId, harness.InventoryGateway.ReleasedReservationIds[0]);
        Assert.Empty(harness.OrderGroups.Items);
    }

    [Fact]
    public async Task OnPaymentAuthorized_CreatesPerVendorSubOrdersAndEmitsOrderGroupPlaced()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var harness = new CheckoutTestHarness(BaseTime);
        Guid buyerId = Guid.CreateVersion7();
        Guid storeA = Guid.CreateVersion7();
        Guid storeB = Guid.CreateVersion7();
        OrderGroup group = await harness.StartValidMultiVendorCheckoutAsync(buyerId, storeA, storeB, ct);
        group.ClearDomainEvents();

        var evt = new PaymentAuthorizedIntegrationEvent(
            Guid.CreateVersion7(),
            harness.Clock.GetUtcNow(),
            group.PaymentIntentId!.Value,
            group.Id.Value,
            buyerId,
            group.GrandTotal.MinorUnits,
            "EGP",
            "Paymob",
            "tx-100");

        await harness.OnPaymentAuthorizedHandler.HandleAsync(CreateConsumeContext(evt), ct);

        Assert.Equal(CheckoutStep.Completed, group.Step);
        Assert.Equal(2, harness.SubOrders.Items.Count);
        Assert.Contains(harness.SubOrders.Items, s => s.StoreId == storeA && s.Subtotal.MinorUnits == 20_000 && s.ShippingFee.MinorUnits == 5_000 && s.Total.MinorUnits == 25_000);
        Assert.Contains(harness.SubOrders.Items, s => s.StoreId == storeB && s.Subtotal.MinorUnits == 15_000 && s.ShippingFee.MinorUnits == 5_000 && s.Total.MinorUnits == 20_000);

        OrderGroupPlacedDomainEvent placed = Assert.IsType<OrderGroupPlacedDomainEvent>(Assert.Single(group.DomainEvents));
        Assert.Equal(group.Id, placed.OrderGroupId);
        Assert.Equal(group.ReservationIds, placed.ReservationIds);
        Assert.Equal(2, placed.SubOrderIds.Count);
        Assert.Empty(harness.PaymentsGateway.VoidedPaymentIntentIds);
    }

    [Fact]
    public async Task OnPaymentAuthorized_AfterExpiry_AutoVoidsLateAuthAndCreatesZeroSubOrders()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var harness = new CheckoutTestHarness(BaseTime);
        Guid buyerId = Guid.CreateVersion7();
        OrderGroup group = await harness.StartValidMultiVendorCheckoutAsync(buyerId, Guid.CreateVersion7(), Guid.CreateVersion7(), ct);

        // ReservationExpired runs first and transitions OrderGroup to Expired
        var expiredEvt = new ReservationExpiredIntegrationEvent(
            Guid.CreateVersion7(),
            harness.Clock.GetUtcNow().AddMinutes(11),
            group.ReservationIds[0],
            group.Id.Value);
        harness.Clock.Advance(TimeSpan.FromMinutes(11));

        await harness.OnReservationExpiredHandler.HandleAsync(CreateConsumeContext(expiredEvt), ct);
        Assert.Equal(CheckoutStep.Expired, group.Step);
        Assert.Single(harness.PaymentsGateway.VoidedPaymentIntentIds);

        // Late PaymentAuthorized arrives after expiry (AR-11) -> auto-void again, zero SubOrders
        var lateAuthEvt = new PaymentAuthorizedIntegrationEvent(
            Guid.CreateVersion7(),
            harness.Clock.GetUtcNow(),
            group.PaymentIntentId!.Value,
            group.Id.Value,
            buyerId,
            group.GrandTotal.MinorUnits,
            "EGP",
            "Paymob",
            "tx-late-1");

        await harness.OnPaymentAuthorizedHandler.HandleAsync(CreateConsumeContext(lateAuthEvt), ct);

        Assert.Equal(CheckoutStep.Expired, group.Step);
        Assert.Empty(harness.SubOrders.Items);
        Assert.Equal(2, harness.PaymentsGateway.VoidedPaymentIntentIds.Count);
        Assert.Equal("LatePaymentAuthorized", harness.PaymentsGateway.VoidReasons[^1]);
    }

    [Fact]
    public async Task OnPaymentAuthorized_PastExpiresAtBeforeReservationExpiredEvent_CompensatesAndAutoVoids()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var harness = new CheckoutTestHarness(BaseTime);
        Guid buyerId = Guid.CreateVersion7();
        OrderGroup group = await harness.StartValidMultiVendorCheckoutAsync(buyerId, Guid.CreateVersion7(), Guid.CreateVersion7(), ct);
        group.ClearDomainEvents();

        harness.Clock.Advance(TimeSpan.FromMinutes(12));

        var lateAuthEvt = new PaymentAuthorizedIntegrationEvent(
            Guid.CreateVersion7(),
            harness.Clock.GetUtcNow(),
            group.PaymentIntentId!.Value,
            group.Id.Value,
            buyerId,
            group.GrandTotal.MinorUnits,
            "EGP",
            "Paymob",
            "tx-late-2");

        await harness.OnPaymentAuthorizedHandler.HandleAsync(CreateConsumeContext(lateAuthEvt), ct);

        Assert.Equal(CheckoutStep.Expired, group.Step);
        Assert.Empty(harness.SubOrders.Items);
        Assert.Single(harness.InventoryGateway.ReleasedReservationIds);
        Assert.Single(harness.PaymentsGateway.VoidedPaymentIntentIds);
        Assert.Equal("LatePaymentAuthorized", harness.PaymentsGateway.VoidReasons[0]);
        OrderGroupRejectedDomainEvent rejected = Assert.IsType<OrderGroupRejectedDomainEvent>(Assert.Single(group.DomainEvents));
        Assert.True(rejected.IsExpired);
    }

    [Fact]
    public async Task OnPaymentFailed_ReleasesStockAndMarksRejectedWithoutVoiding()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var harness = new CheckoutTestHarness(BaseTime);
        Guid buyerId = Guid.CreateVersion7();
        OrderGroup group = await harness.StartValidMultiVendorCheckoutAsync(buyerId, Guid.CreateVersion7(), Guid.CreateVersion7(), ct);
        group.ClearDomainEvents();

        var failedEvt = new PaymentFailedIntegrationEvent(
            Guid.CreateVersion7(),
            harness.Clock.GetUtcNow(),
            group.PaymentIntentId!.Value,
            group.Id.Value,
            buyerId,
            "3DS authentication declined",
            "Paymob",
            "tx-fail-1");

        await harness.OnPaymentFailedHandler.HandleAsync(CreateConsumeContext(failedEvt), ct);

        Assert.Equal(CheckoutStep.Rejected, group.Step);
        Assert.Single(harness.InventoryGateway.ReleasedReservationIds);
        Assert.Empty(harness.PaymentsGateway.VoidedPaymentIntentIds);
        OrderGroupRejectedDomainEvent rejected = Assert.IsType<OrderGroupRejectedDomainEvent>(Assert.Single(group.DomainEvents));
        Assert.False(rejected.IsExpired);
        Assert.Equal("3DS authentication declined", rejected.Reason);
    }

    [Fact]
    public async Task OnReservationExpired_WhenAlreadyCompleted_IsSafeNoOp()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var harness = new CheckoutTestHarness(BaseTime);
        Guid buyerId = Guid.CreateVersion7();
        OrderGroup group = await harness.StartValidMultiVendorCheckoutAsync(buyerId, Guid.CreateVersion7(), Guid.CreateVersion7(), ct);

        var authEvt = new PaymentAuthorizedIntegrationEvent(
            Guid.CreateVersion7(),
            harness.Clock.GetUtcNow(),
            group.PaymentIntentId!.Value,
            group.Id.Value,
            buyerId,
            group.GrandTotal.MinorUnits,
            "EGP",
            "Paymob",
            "tx-ok");
        await harness.OnPaymentAuthorizedHandler.HandleAsync(CreateConsumeContext(authEvt), ct);
        Assert.Equal(CheckoutStep.Completed, group.Step);

        var expiredEvt = new ReservationExpiredIntegrationEvent(
            Guid.CreateVersion7(),
            harness.Clock.GetUtcNow().AddMinutes(10),
            group.ReservationIds[0],
            group.Id.Value);
        await harness.OnReservationExpiredHandler.HandleAsync(CreateConsumeContext(expiredEvt), ct);

        Assert.Equal(CheckoutStep.Completed, group.Step);
        Assert.Empty(harness.PaymentsGateway.VoidedPaymentIntentIds);
        Assert.Empty(harness.InventoryGateway.ReleasedReservationIds);
    }

    [Fact]
    public async Task OnReservationExpired_WhenVoidReturnsPluralInvalidStatusTransition_TreatsAsIdempotent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var harness = new CheckoutTestHarness(BaseTime);
        Guid buyerId = Guid.CreateVersion7();
        OrderGroup group = await harness.StartValidMultiVendorCheckoutAsync(buyerId, Guid.CreateVersion7(), Guid.CreateVersion7(), ct);

        harness.PaymentsGateway.VoidResultOverride = new PaymentOperationResultDto(
            false,
            group.PaymentIntentId!.Value,
            "Voided",
            0,
            0,
            "Payments.InvalidStatusTransition",
            "Cannot transition payment from Voided to Voided.");

        var expiredEvt = new ReservationExpiredIntegrationEvent(
            Guid.CreateVersion7(),
            harness.Clock.GetUtcNow().AddMinutes(11),
            group.ReservationIds[0],
            group.Id.Value);
        harness.Clock.Advance(TimeSpan.FromMinutes(11));

        await harness.OnReservationExpiredHandler.HandleAsync(CreateConsumeContext(expiredEvt), ct);

        Assert.Equal(CheckoutStep.Expired, group.Step);
        Assert.Single(harness.PaymentsGateway.VoidedPaymentIntentIds);
    }

    [Theory]
    [InlineData("Inventory.Reservation.NotFound")]
    [InlineData("Inventory.Reservation.AlreadyReleased")]
    [InlineData("Inventory.Reservation.AlreadyExpired")]
    public async Task OnPaymentFailed_WhenReleaseReturnsIdempotentInventoryError_TreatsAsIdempotent(string errorCode)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var harness = new CheckoutTestHarness(BaseTime);
        Guid buyerId = Guid.CreateVersion7();
        OrderGroup group = await harness.StartValidMultiVendorCheckoutAsync(buyerId, Guid.CreateVersion7(), Guid.CreateVersion7(), ct);

        harness.InventoryGateway.ReleaseResultOverride = new ReservationOperationResultDto(
            false,
            errorCode,
            "Reservation already closed.");

        var failedEvt = new PaymentFailedIntegrationEvent(
            Guid.CreateVersion7(),
            harness.Clock.GetUtcNow(),
            group.PaymentIntentId!.Value,
            group.Id.Value,
            buyerId,
            "3DS authentication declined",
            "Paymob",
            "tx-fail-idem");

        await harness.OnPaymentFailedHandler.HandleAsync(CreateConsumeContext(failedEvt), ct);

        Assert.Equal(CheckoutStep.Rejected, group.Step);
        Assert.Single(harness.InventoryGateway.ReleasedReservationIds);
    }

    [Fact]
    public async Task GetCheckoutStatus_EnforcesBuyerOwnership()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var harness = new CheckoutTestHarness(BaseTime);
        Guid buyerId = Guid.CreateVersion7();
        Guid otherBuyerId = Guid.CreateVersion7();
        OrderGroup group = await harness.StartValidMultiVendorCheckoutAsync(buyerId, Guid.CreateVersion7(), Guid.CreateVersion7(), ct);

        Result<CheckoutStatusDto> ownerResult = await harness.GetCheckoutStatusHandler.HandleAsync(
            new GetCheckoutStatusQuery(buyerId, group.Id.Value),
            ct);
        Assert.True(ownerResult.IsSuccess);
        Assert.Equal(group.Id.Value, ownerResult.Value.OrderGroupId);
        Assert.Equal("PaymentInitiated", ownerResult.Value.Step);

        Result<CheckoutStatusDto> foreignResult = await harness.GetCheckoutStatusHandler.HandleAsync(
            new GetCheckoutStatusQuery(otherBuyerId, group.Id.Value),
            ct);
        Assert.True(foreignResult.IsFailure);
        Assert.Equal(ErrorType.NotFound, foreignResult.Error.Type);
    }

    private static ConsumeContext<TEvent> CreateConsumeContext<TEvent>(TEvent message)
        where TEvent : class =>
        new(
            Message: message,
            EventId: Guid.CreateVersion7(),
            EventType: typeof(TEvent).Name,
            Version: 1,
            OccurredAt: BaseTime,
            AggregateId: Guid.CreateVersion7().ToString(),
            AggregateVersion: 1,
            CorrelationId: "corr-test",
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);

    private sealed class CheckoutTestHarness
    {
        public CheckoutTestHarness(DateTimeOffset now)
        {
            Clock = new FakeTimeProvider(now);
            Carts = new FakeCartRepository();
            OrderGroups = new FakeOrderGroupRepository();
            SubOrders = new FakeSubOrderRepository();
            IdentityGateway = new FakeIdentityCheckoutGateway();
            PricingGateway = new FakePricingCheckoutGateway(CallSequence, Clock);
            InventoryGateway = new FakeInventoryCheckoutGateway(CallSequence, Clock);
            PaymentsGateway = new FakePaymentsCheckoutGateway(CallSequence);

            StartCheckoutHandler = new StartCheckoutCommandHandler(
                Carts,
                OrderGroups,
                IdentityGateway,
                PricingGateway,
                InventoryGateway,
                PaymentsGateway,
                Clock,
                NullLogger<StartCheckoutCommandHandler>.Instance);

            GetCheckoutStatusHandler = new GetCheckoutStatusQueryHandler(OrderGroups);

            var compensation = new CheckoutSagaCompensation(
                InventoryGateway,
                PaymentsGateway,
                Clock,
                NullLogger<CheckoutSagaCompensation>.Instance);

            OnPaymentAuthorizedHandler = new OnPaymentAuthorizedHandler(
                OrderGroups,
                SubOrders,
                compensation,
                Clock,
                NullLogger<OnPaymentAuthorizedHandler>.Instance);

            OnPaymentFailedHandler = new OnPaymentFailedHandler(
                OrderGroups,
                compensation,
                NullLogger<OnPaymentFailedHandler>.Instance);

            OnReservationExpiredHandler = new OnReservationExpiredHandler(
                OrderGroups,
                compensation,
                NullLogger<OnReservationExpiredHandler>.Instance);
        }

        public List<string> CallSequence { get; } = [];

        public FakeTimeProvider Clock { get; }

        public FakeCartRepository Carts { get; }

        public FakeOrderGroupRepository OrderGroups { get; }

        public FakeSubOrderRepository SubOrders { get; }

        public FakeIdentityCheckoutGateway IdentityGateway { get; }

        public FakePricingCheckoutGateway PricingGateway { get; }

        public FakeInventoryCheckoutGateway InventoryGateway { get; }

        public FakePaymentsCheckoutGateway PaymentsGateway { get; }

        public StartCheckoutCommandHandler StartCheckoutHandler { get; }

        public GetCheckoutStatusQueryHandler GetCheckoutStatusHandler { get; }

        public OnPaymentAuthorizedHandler OnPaymentAuthorizedHandler { get; }

        public OnPaymentFailedHandler OnPaymentFailedHandler { get; }

        public OnReservationExpiredHandler OnReservationExpiredHandler { get; }

        public void SeedMultiVendorCart(
            Guid buyerId,
            Guid storeA,
            Guid skuA,
            int qtyA,
            Guid storeB,
            Guid skuB,
            int qtyB)
        {
            Cart cart = Cart.CreateForBuyer(buyerId, Clock).Value;
            Assert.True(cart.AddItem(skuA, storeA, Quantity.CreatePositive(qtyA).Value, Clock).IsSuccess);
            Assert.True(cart.AddItem(skuB, storeB, Quantity.CreatePositive(qtyB).Value, Clock).IsSuccess);
            Carts.Carts.Add(cart);

            PricingGateway.StoreBySku[skuA] = (storeA, "SKU-A", 10_000);
            PricingGateway.StoreBySku[skuB] = (storeB, "SKU-B", 15_000);
        }

        public async Task<OrderGroup> StartValidMultiVendorCheckoutAsync(
            Guid buyerId,
            Guid storeA,
            Guid storeB,
            CancellationToken ct)
        {
            SeedMultiVendorCart(buyerId, storeA, Guid.CreateVersion7(), 2, storeB, Guid.CreateVersion7(), 1);
            Result<StartCheckoutResponse> result = await StartCheckoutHandler.HandleAsync(
                new StartCheckoutCommand(buyerId, EmailVerifiedClaim: true, "idem-" + Guid.CreateVersion7(), "Card", CairoAddress),
                ct);
            Assert.True(result.IsSuccess);
            return OrderGroups.Items.Single(g => g.Id.Value == result.Value.OrderGroupId);
        }
    }
}
