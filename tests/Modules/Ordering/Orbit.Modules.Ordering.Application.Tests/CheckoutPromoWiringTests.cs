using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Idempotency;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.BuildingBlocks.Presentation.Idempotency;
using Orbit.Modules.Ordering.Application.Abstractions;
using Orbit.Modules.Ordering.Application.Checkout;
using Orbit.Modules.Ordering.Application.Checkout.StartCheckout;
using Orbit.Modules.Ordering.Application.IntegrationEventHandlers;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Checkout.Events;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Infrastructure.Messaging;
using Orbit.Modules.Ordering.Presentation;
using Orbit.Modules.Ordering.Presentation.Checkout;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Ordering.Application.Tests;

public sealed class CheckoutPromoWiringTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 7, 18, 0, 0, TimeSpan.Zero);

    private static readonly StartCheckoutAddressInput ValidAddress = new(
        "Mona Hassan",
        "+201001112233",
        "14 Maadi St",
        null,
        "Cairo",
        "EG-C",
        "11728",
        "EG");

    [Fact]
    public async Task StartCheckout_WhenBasketBelowCouponMinimum_ReturnsProblemDetailsRefusalWithoutReservingStock()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid buyerId = Guid.CreateVersion7(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid skuId = Guid.CreateVersion7(BaseTime);

        await using PromoCheckoutTestHost host = await PromoCheckoutTestHost.CreateAsync(BaseTime, ct);

        // Cart subtotal = 400 EGP (40_000 minor units), below 500 EGP (50_000 minor units) minimum.
        Cart cart = Cart.CreateForBuyer(buyerId, host.Clock).Value;
        Assert.True(cart.AddItem(skuId, storeId, Quantity.CreatePositive(1).Value, host.Clock).IsSuccess);
        host.Carts.Carts.Add(cart);

        host.PricingGateway.Handler = req =>
        {
            Assert.Equal("save20", req.CouponCode);
            return Result.Success(new PriceCartResultDto(
                Succeeded: false,
                Snapshot: null,
                ErrorCode: "Pricing.Engine.CouponMinimumBasketNotMet",
                ErrorDescription: "Eligible discounted subtotal is below the coupon minimum basket.",
                FailedSkuId: null,
                ErrorType: "Validation"));
        };

        using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/ordering/checkout")
        {
            Content = JsonContent.Create(new StartCheckoutRequest("Card", ValidAddress, CouponCode: "save20")),
        };
        request.Headers.Add(PromoTestAuthHandler.UserIdHeader, buyerId.ToString());
        request.Headers.Add(PromoTestAuthHandler.EmailVerifiedHeader, "true");
        request.Headers.Add(IdempotencyHttpHeaders.HeaderName, "idem-min-basket-refusal");

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        ProblemDetails? problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(ct);
        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
        Assert.Contains("minimum basket", problem.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.True(problem.Extensions.TryGetValue(ProblemDetailsMapper.CodeKey, out object? rawCode));
        Assert.Equal("Pricing.Engine.CouponMinimumBasketNotMet", ((JsonElement)rawCode!).GetString());

        Assert.Empty(host.OrderGroups.Items);
        Assert.Equal(["PriceCart"], host.CallSequence);
    }

    [Fact]
    public async Task StartCheckout_WithCapped20PercentPromoOn2000Basket_FreezesExact200ProRataAcrossLinesAndPublishesEvent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        FakeCartRepository carts = new();
        FakeOrderGroupRepository orderGroups = new();
        FakeSubOrderRepository subOrders = new();
        List<string> calls = [];
        FakeIdentityCheckoutGateway identityGateway = new() { IsVerified = true };
        ConfigurablePricingCheckoutGateway pricingGateway = new(calls);
        FakeInventoryCheckoutGateway inventoryGateway = new(calls, clock);
        FakePaymentsCheckoutGateway paymentsGateway = new(calls);

        Guid buyerId = Guid.CreateVersion7(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid skuA = Guid.CreateVersion7(BaseTime);
        Guid skuB = Guid.CreateVersion7(BaseTime);
        Guid couponId = Guid.CreateVersion7(BaseTime);
        Guid promoId = Guid.CreateVersion7(BaseTime);

        // Cart = 1200 EGP (120_000) + 800 EGP (80_000) = 2000 EGP (200_000 minor units).
        // 20% off capped at 200 EGP (20_000 minor units) => pro-rata: 120 EGP (12_000) on line 1, 80 EGP (8_000) on line 2.
        Cart cart = Cart.CreateForBuyer(buyerId, clock).Value;
        Assert.True(cart.AddItem(skuA, storeId, Quantity.CreatePositive(1).Value, clock).IsSuccess);
        Assert.True(cart.AddItem(skuB, storeId, Quantity.CreatePositive(1).Value, clock).IsSuccess);
        carts.Carts.Add(cart);

        PriceCartRequestDto? capturedRequest = null;
        pricingGateway.Handler = req =>
        {
            capturedRequest = req;
            long line1Net = 108_000;
            long line2Net = 72_000;
            long line1Tax = Money.RoundBankers(line1Net * 0.14m / 1.14m);
            long line2Tax = Money.RoundBankers(line2Net * 0.14m / 1.14m);

            PriceSnapshotDto snapshot = new(
                SnapshotId: Guid.CreateVersion7(BaseTime),
                PricedAt: BaseTime,
                CurrencyCode: "EGP",
                Lines:
                [
                    new PriceSnapshotLineDto(skuA, storeId, "SKU-A", 1, 120_000, 120_000, 12_000, line1Net, 0.14m, line1Tax, 0.10m, "EGP"),
                    new PriceSnapshotLineDto(skuB, storeId, "SKU-B", 1, 80_000, 80_000, 8_000, line2Net, 0.14m, line2Tax, 0.10m, "EGP"),
                ],
                VendorShippings: [new VendorShippingBreakdownDto(storeId, 5_000, "EGP")],
                TotalGrossMinorUnits: 200_000,
                TotalDiscountMinorUnits: 20_000,
                TotalNetMinorUnits: 180_000,
                TotalTaxMinorUnits: line1Tax + line2Tax,
                TotalShippingMinorUnits: 5_000,
                GrandTotalMinorUnits: 185_000,
                AppliedCouponId: couponId,
                AppliedCouponCode: "SAVE20",
                AppliedCouponDiscountMinorUnits: 20_000,
                AppliedPromotions:
                [
                    new AppliedPromotionDiscountDto(promoId, storeId, "Vendor Promo", 0, "EGP"),
                ]);

            return Result.Success(new PriceCartResultDto(true, snapshot, null, null, null));
        };

        StartCheckoutCommandHandler startHandler = new(
            carts,
            orderGroups,
            identityGateway,
            pricingGateway,
            inventoryGateway,
            paymentsGateway,
            clock,
            NullLogger<StartCheckoutCommandHandler>.Instance);

        Result<StartCheckoutResponse> startResult = await startHandler.HandleAsync(
            new StartCheckoutCommand(buyerId, EmailVerifiedClaim: true, "idem-promo-2000", "Card", ValidAddress, CouponCode: " save20 "),
            ct);

        Assert.True(startResult.IsSuccess);
        Assert.NotNull(capturedRequest);
        Assert.Equal(" save20 ", capturedRequest.CouponCode);
        Assert.Equal(185_000, startResult.Value.GrandTotalMinorUnits);

        OrderGroup orderGroup = Assert.Single(orderGroups.Items);
        Assert.Equal("SAVE20", orderGroup.CouponCode);
        Assert.NotNull(orderGroup.PricingSnapshot);
        Assert.Equal(couponId, orderGroup.PricingSnapshot.AppliedCouponId);
        Assert.Equal("SAVE20", orderGroup.PricingSnapshot.AppliedCouponCode);
        Assert.Equal(20_000, orderGroup.PricingSnapshot.AppliedCouponDiscountMinorUnits);
        Assert.Equal(20_000, orderGroup.PricingSnapshot.Lines.Sum(l => l.DiscountAmountMinorUnits));
        Assert.Equal(12_000, orderGroup.PricingSnapshot.Lines.Single(l => l.SkuId == skuA).DiscountAmountMinorUnits);
        Assert.Equal(8_000, orderGroup.PricingSnapshot.Lines.Single(l => l.SkuId == skuB).DiscountAmountMinorUnits);

        // Advance checkout via PaymentAuthorized and verify OrderLine.PriceSnapshot + OrderGroupPlacedIntegrationEvent.
        CheckoutSagaCompensation compensation = new(
            inventoryGateway,
            paymentsGateway,
            clock,
            NullLogger<CheckoutSagaCompensation>.Instance);
        OnPaymentAuthorizedHandler paymentAuthorizedHandler = new(
            orderGroups,
            subOrders,
            compensation,
            clock,
            NullLogger<OnPaymentAuthorizedHandler>.Instance);

        PaymentAuthorizedIntegrationEvent authEvent = new(
            Guid.CreateVersion7(BaseTime),
            BaseTime,
            orderGroup.PaymentIntentId!.Value,
            orderGroup.Id.Value,
            buyerId,
            orderGroup.GrandTotal.MinorUnits,
            "EGP",
            "Paymob",
            "auth-ref-1");

        await paymentAuthorizedHandler.HandleAsync(
            new ConsumeContext<PaymentAuthorizedIntegrationEvent>(
                authEvent, authEvent.EventId, PaymentsEventTypes.PaymentAuthorized, 1, BaseTime,
                authEvent.PaymentIntentId.ToString("D"), 1, null, null, null, 1, 0),
            ct);

        SubOrder subOrder = Assert.Single(subOrders.Items);
        Assert.Equal(180_000, subOrder.Subtotal.MinorUnits);
        Assert.Equal(185_000, subOrder.Total.MinorUnits);

        OrderLine lineA = subOrder.Lines.Single(l => l.SkuId == skuA);
        OrderLine lineB = subOrder.Lines.Single(l => l.SkuId == skuB);
        Assert.Equal(12_000, lineA.PriceSnapshot.DiscountAmount.MinorUnits);
        Assert.Equal(108_000, lineA.PriceSnapshot.NetAmount.MinorUnits);
        Assert.Equal(8_000, lineB.PriceSnapshot.DiscountAmount.MinorUnits);
        Assert.Equal(72_000, lineB.PriceSnapshot.NetAmount.MinorUnits);

        OrderGroupPlacedDomainEvent placedDomain = Assert.Single(orderGroup.DomainEvents.OfType<OrderGroupPlacedDomainEvent>());
        OrderingOutboxEventMapper mapper = new();
        OutboxEventDescriptor? descriptor = mapper.Map(placedDomain);
        Assert.NotNull(descriptor);
        OrderGroupPlacedIntegrationEvent placedEvent = Assert.IsType<OrderGroupPlacedIntegrationEvent>(descriptor.Payload);

        Assert.Equal("SAVE20", placedEvent.CouponCode);
        Assert.Equal(couponId, placedEvent.AppliedCouponId);
        Assert.Equal(20_000, placedEvent.AppliedCouponDiscountMinorUnits);
        Assert.NotNull(placedEvent.AppliedPromotions);
        OrderGroupAppliedPromotionItem appliedPromo = Assert.Single(placedEvent.AppliedPromotions);
        Assert.Equal(promoId, appliedPromo.PromotionId);
        Assert.Equal(storeId, appliedPromo.StoreId);
    }

    private sealed class ConfigurablePricingCheckoutGateway(List<string> callSequence) : IPricingCheckoutGateway
    {
        public Func<PriceCartRequestDto, Result<PriceCartResultDto>>? Handler { get; set; }

        public Task<Result<PriceCartResultDto>> PriceCartAsync(
            PriceCartRequestDto request,
            CancellationToken cancellationToken)
        {
            callSequence.Add("PriceCart");
            return Task.FromResult(Handler!(request));
        }

        public Task<Result<RedeemCouponResultDto>> RedeemCouponAsync(
            RedeemCouponRequestDto request,
            CancellationToken cancellationToken)
        {
            callSequence.Add("RedeemCoupon");
            return Task.FromResult(Result.Success(new RedeemCouponResultDto(true, Guid.CreateVersion7(), 1, 100, false, null, null)));
        }

        public Task<Result<RevertCouponRedemptionResultDto>> RevertCouponRedemptionAsync(
            RevertCouponRedemptionRequestDto request,
            CancellationToken cancellationToken)
        {
            callSequence.Add("RevertCouponRedemption");
            return Task.FromResult(Result.Success(new RevertCouponRedemptionResultDto(1, 0)));
        }

        public Task<Result<ReservePromotionBudgetsResultDto>> ReservePromotionBudgetsAsync(
            ReservePromotionBudgetsRequestDto request,
            CancellationToken cancellationToken)
        {
            callSequence.Add("ReservePromotionBudgets");
            return Task.FromResult(Result.Success(new ReservePromotionBudgetsResultDto(true, [.. request.Lines.Select(_ => Guid.CreateVersion7())], null, null, null)));
        }

        public Task<Result<ReleasePromotionBudgetsResultDto>> ReleasePromotionBudgetsAsync(
            ReleasePromotionBudgetsRequestDto request,
            CancellationToken cancellationToken)
        {
            callSequence.Add("ReleasePromotionBudgets");
            return Task.FromResult(Result.Success(new ReleasePromotionBudgetsResultDto(1)));
        }
    }

    private sealed class PromoCheckoutTestHost : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private PromoCheckoutTestHost(
            WebApplication app,
            FakeTimeProvider clock,
            FakeCartRepository carts,
            FakeOrderGroupRepository orderGroups,
            ConfigurablePricingCheckoutGateway pricingGateway,
            List<string> callSequence)
        {
            _app = app;
            Clock = clock;
            Carts = carts;
            OrderGroups = orderGroups;
            PricingGateway = pricingGateway;
            CallSequence = callSequence;
            Client = app.GetTestClient();
        }

        public HttpClient Client { get; }

        public FakeTimeProvider Clock { get; }

        public FakeCartRepository Carts { get; }

        public FakeOrderGroupRepository OrderGroups { get; }

        public ConfigurablePricingCheckoutGateway PricingGateway { get; }

        public List<string> CallSequence { get; }

        public static async Task<PromoCheckoutTestHost> CreateAsync(DateTimeOffset now, CancellationToken ct)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();

            FakeTimeProvider clock = new(now);
            FakeCartRepository carts = new();
            FakeOrderGroupRepository orderGroups = new();
            FakeSubOrderRepository subOrders = new();
            List<string> calls = [];
            FakeIdentityCheckoutGateway identityGateway = new();
            ConfigurablePricingCheckoutGateway pricingGateway = new(calls);
            FakeInventoryCheckoutGateway inventoryGateway = new(calls, clock);
            FakePaymentsCheckoutGateway paymentsGateway = new(calls);
            InMemoryPromoTestIdempotencyStore idempotencyStore = new();

            builder.Services.AddSingleton<TimeProvider>(clock);
            builder.Services.AddSingleton<ICartRepository>(carts);
            builder.Services.AddSingleton<IOrderGroupRepository>(orderGroups);
            builder.Services.AddSingleton<ISubOrderRepository>(subOrders);
            builder.Services.AddSingleton<IIdentityCheckoutGateway>(identityGateway);
            builder.Services.AddSingleton<IPricingCheckoutGateway>(pricingGateway);
            builder.Services.AddSingleton<IInventoryCheckoutGateway>(inventoryGateway);
            builder.Services.AddSingleton<IPaymentsCheckoutGateway>(paymentsGateway);
            builder.Services.AddSingleton<IOrderingUnitOfWork, NoOpUnitOfWork>();
            builder.Services.AddModuleUnitOfWork<IOrderingUnitOfWork, IOrderingUnitOfWork>();
            builder.Services.AddSingleton<IIdempotencyStore>(idempotencyStore);
            builder.Services.AddOrbitIdempotency();
            builder.Services.AddOrbitDispatcher(options =>
                options.RegisterServicesFromAssemblyContaining<IOrderingUnitOfWork>());

            builder.Services.AddAuthentication(PromoTestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, PromoTestAuthHandler>(PromoTestAuthHandler.SchemeName, _ => { });
            builder.Services.AddOrderingAuthorization();
            builder.Services.AddProblemDetails();

            WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapOrderingEndpoints();

            await app.StartAsync(ct).ConfigureAwait(false);
            return new PromoCheckoutTestHost(app, clock, carts, orderGroups, pricingGateway, calls);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class NoOpUnitOfWork : IOrderingUnitOfWork
    {
        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IUnitOfWorkTransaction>(new Tx());

        private sealed class Tx : IUnitOfWorkTransaction
        {
            public Task CommitAsync(CancellationToken cancellationToken) => Task.CompletedTask;

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class InMemoryPromoTestIdempotencyStore : IIdempotencyStore
    {
        private readonly Dictionary<(string Scope, string Key), (string Hash, bool Completed, SerializedIdempotencyResult? Result)> _entries = [];

        public Task<IdempotencyEntry<TResponse>> TryBeginAsync<TResponse>(IdempotencyRequest request, CancellationToken cancellationToken)
            where TResponse : Result
        {
            (string Scope, string Key) composite = (request.Scope, request.Key);
            if (_entries.TryGetValue(composite, out var existing))
            {
                if (!string.Equals(existing.Hash, request.RequestHash, StringComparison.Ordinal))
                {
                    return Task.FromResult(IdempotencyEntry.PayloadMismatch<TResponse>());
                }

                if (!existing.Completed)
                {
                    return Task.FromResult(IdempotencyEntry.InProgress<TResponse>());
                }

                return Task.FromResult(IdempotencyEntry.Completed(IdempotencyResultSerializer.Deserialize<TResponse>(existing.Result!)));
            }

            _entries[composite] = (request.RequestHash, false, null);
            return Task.FromResult(IdempotencyEntry.Started<TResponse>(Guid.CreateVersion7()));
        }

        public Task CompleteAsync<TResponse>(IdempotencyRequest request, Guid reservationId, TResponse response, CancellationToken cancellationToken)
            where TResponse : Result
        {
            _entries[(request.Scope, request.Key)] = (request.RequestHash, true, IdempotencyResultSerializer.Serialize(response));
            return Task.CompletedTask;
        }

        public Task ReleaseAsync(IdempotencyRequest request, Guid reservationId, CancellationToken cancellationToken)
        {
            _entries.Remove((request.Scope, request.Key));
            return Task.CompletedTask;
        }
    }

    private sealed class PromoTestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "PromoCheckoutTestScheme";
        public const string UserIdHeader = "X-Test-User-Id";
        public const string EmailVerifiedHeader = "X-Test-Email-Verified";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(UserIdHeader, out var values) ||
                string.IsNullOrWhiteSpace(values.ToString()))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            List<Claim> claims = [new("user_id", values.ToString())];
            if (Request.Headers.TryGetValue(EmailVerifiedHeader, out var verified) &&
                !string.IsNullOrWhiteSpace(verified.ToString()))
            {
                claims.Add(new Claim("email_verified", verified.ToString()));
            }

            ClaimsIdentity identity = new(claims, SchemeName);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
        }
    }
}
