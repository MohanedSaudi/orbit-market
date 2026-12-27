using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Idempotency;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Ordering.Application.Abstractions;
using Orbit.Modules.Ordering.Application.Checkout;
using Orbit.Modules.Ordering.Application.Checkout.StartCheckout;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Ordering.Application.Tests;

public sealed class StartCheckoutCapReservationAndCompensationTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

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
    public async Task StartCheckout_WhenCouponCapExhausted_ReturnsConflictBeforeStockOrPayment()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CapCheckoutHarness harness = new(BaseTime, globalCouponCap: 0, promoBudgetMinorUnits: 50_000);
        Guid buyerId = harness.SeedBuyerCart();

        Result<StartCheckoutResponse> result = await harness.Handler.HandleAsync(
            new StartCheckoutCommand(buyerId, true, "idem-cap-0", "Card", CairoAddress, "SAVE20"),
            ct);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Conflict, result.Error.Type);
        Assert.Equal("Pricing.Coupon.Exhausted", result.Error.Code);
        Assert.Equal(["PriceCart", "RedeemCoupon"], harness.Calls);
        Assert.Empty(harness.Inventory.ReleasedReservationIds);
        Assert.Empty(harness.OrderGroups.Items);
    }

    [Fact]
    public async Task StartCheckout_ConcurrentCallsWithGlobalCapOne_AllowsOnlyOneAndLeaksZeroHolds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CapCheckoutHarness harness = new(BaseTime, globalCouponCap: 1, promoBudgetMinorUnits: 50_000);
        Guid buyerA = harness.SeedBuyerCart();
        Guid buyerB = harness.SeedBuyerCart();

        Task<Result<StartCheckoutResponse>> taskA = harness.Handler.HandleAsync(
            new StartCheckoutCommand(buyerA, true, "idem-race-a", "Card", CairoAddress, "SAVE20"),
            ct);
        Task<Result<StartCheckoutResponse>> taskB = harness.Handler.HandleAsync(
            new StartCheckoutCommand(buyerB, true, "idem-race-b", "Card", CairoAddress, "SAVE20"),
            ct);

        Result<StartCheckoutResponse>[] results = await Task.WhenAll(taskA, taskB);

        Assert.Single(results, r => r.IsSuccess);
        Result<StartCheckoutResponse> failed = Assert.Single(results, r => r.IsFailure);
        Assert.Equal(ErrorType.Conflict, failed.Error.Type);
        Assert.Equal("Pricing.Coupon.Exhausted", failed.Error.Code);
        Assert.Equal(1, harness.Pricing.ActiveCouponCount);
        Assert.Equal(10_000, harness.Pricing.SpentPromoBudget);
        Assert.Single(harness.OrderGroups.Items);
    }

    [Fact]
    public async Task StartCheckout_WhenPromotionBudgetExhausted_RevertsCouponAndSkipsStockAndPayment()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CapCheckoutHarness harness = new(BaseTime, globalCouponCap: 5, promoBudgetMinorUnits: 5_000);
        Guid buyerId = harness.SeedBuyerCart();

        Result<StartCheckoutResponse> result = await harness.Handler.HandleAsync(
            new StartCheckoutCommand(buyerId, true, "idem-promo-cap", "Card", CairoAddress, "SAVE20"),
            ct);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Conflict, result.Error.Type);
        Assert.Equal("Pricing.Promotion.BudgetExhausted", result.Error.Code);
        Assert.Equal(["PriceCart", "RedeemCoupon", "ReservePromotionBudgets", "RevertCouponRedemption"], harness.Calls);
        Assert.Equal(0, harness.Pricing.ActiveCouponCount);
        Assert.Equal(0, harness.Pricing.SpentPromoBudget);
        Assert.Empty(harness.OrderGroups.Items);
    }

    [Fact]
    public async Task StartCheckout_WhenReserveStockFails_CompensatesCouponAndPromotionBudgets()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CapCheckoutHarness harness = new(BaseTime, globalCouponCap: 5, promoBudgetMinorUnits: 50_000);
        Guid buyerId = harness.SeedBuyerCart();
        harness.Inventory.ReserveFailure = Error.Conflict("Inventory.Stock.InsufficientStock", "Out of stock.");

        Result<StartCheckoutResponse> result = await harness.Handler.HandleAsync(
            new StartCheckoutCommand(buyerId, true, "idem-stock-fail", "Card", CairoAddress, "SAVE20"),
            ct);

        Assert.True(result.IsFailure);
        Assert.Equal("Inventory.Stock.InsufficientStock", result.Error.Code);
        Assert.Equal(0, harness.Pricing.ActiveCouponCount);
        Assert.Equal(0, harness.Pricing.SpentPromoBudget);
        Assert.DoesNotContain("InitiatePayment", harness.Calls);
        Assert.Contains("ReleasePromotionBudgets", harness.Calls);
        Assert.Contains("RevertCouponRedemption", harness.Calls);
        Assert.Empty(harness.OrderGroups.Items);
    }

    [Fact]
    public async Task StartCheckout_WhenInitiatePaymentFails_CompensatesStockCouponAndPromotionBudgets()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CapCheckoutHarness harness = new(BaseTime, globalCouponCap: 5, promoBudgetMinorUnits: 50_000);
        Guid buyerId = harness.SeedBuyerCart();
        harness.Payments.InitiateFailure = Error.Failure("Payments.ProviderError", "Gateway error.");

        Result<StartCheckoutResponse> result = await harness.Handler.HandleAsync(
            new StartCheckoutCommand(buyerId, true, "idem-pay-fail", "Card", CairoAddress, "SAVE20"),
            ct);

        Assert.True(result.IsFailure);
        Assert.Equal("Payments.ProviderError", result.Error.Code);
        Assert.Single(harness.Inventory.ReleasedReservationIds);
        Assert.Equal(0, harness.Pricing.ActiveCouponCount);
        Assert.Equal(0, harness.Pricing.SpentPromoBudget);
        Assert.Empty(harness.OrderGroups.Items);
    }

    [Fact]
    public async Task StartCheckout_WhenUnitOfWorkCommitFails_CompensatesStockCouponAndPromotionBudgets()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CapCheckoutHarness harness = new(BaseTime, globalCouponCap: 5, promoBudgetMinorUnits: 50_000);
        Guid buyerId = harness.SeedBuyerCart();

        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(harness.Clock);
        services.AddSingleton<ICartRepository>(harness.Carts);
        services.AddSingleton<IOrderGroupRepository>(harness.OrderGroups);
        services.AddSingleton<IIdentityCheckoutGateway>(harness.Identity);
        services.AddSingleton<IPricingCheckoutGateway>(harness.Pricing);
        services.AddSingleton<IInventoryCheckoutGateway>(harness.Inventory);
        services.AddSingleton<IPaymentsCheckoutGateway>(harness.Payments);
        services.AddScoped<IOrderingUnitOfWork, FailingCommitOrderingUnitOfWork>();
        services.AddModuleUnitOfWork<IOrderingUnitOfWork, IOrderingUnitOfWork>();
        services.AddSingleton<IIdempotencyStore, InMemoryIdempotencyStore>();
        services.AddOrbitIdempotency();
        services.AddOrbitDispatcher(options =>
            options.RegisterServicesFromAssemblyContaining<IOrderingUnitOfWork>());

        await using ServiceProvider sp = services.BuildServiceProvider();
        await using AsyncServiceScope scope = sp.CreateAsyncScope();
        IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        Result<StartCheckoutResponse> result = await dispatcher.SendAsync(
            new StartCheckoutCommand(buyerId, true, "idem-commit-fail", "Card", CairoAddress, "SAVE20"),
            ct);

        Assert.True(result.IsFailure);
        Assert.Equal("General.Unexpected", result.Error.Code);
        Assert.Single(harness.Inventory.ReleasedReservationIds);
        Assert.Equal(0, harness.Pricing.ActiveCouponCount);
        Assert.Equal(0, harness.Pricing.SpentPromoBudget);
    }

    private sealed class CapCheckoutHarness
    {
        public CapCheckoutHarness(DateTimeOffset now, int globalCouponCap, long promoBudgetMinorUnits)
        {
            Clock = new FakeTimeProvider(now);
            Carts = new FakeCartRepository();
            OrderGroups = new FakeOrderGroupRepository();
            Identity = new FakeIdentityCheckoutGateway { IsVerified = true };
            StoreId = Guid.CreateVersion7(now);
            SkuId = Guid.CreateVersion7(now);
            CouponId = Guid.CreateVersion7(now);
            PromotionId = Guid.CreateVersion7(now);
            Pricing = new AtomicInMemoryPricingGateway(Calls, Clock, StoreId, SkuId, CouponId, PromotionId, globalCouponCap, promoBudgetMinorUnits);
            Inventory = new FakeInventoryCheckoutGateway(Calls, Clock);
            Payments = new FakePaymentsCheckoutGateway(Calls);
            Handler = new StartCheckoutCommandHandler(
                Carts,
                OrderGroups,
                Identity,
                Pricing,
                Inventory,
                Payments,
                Clock,
                NullLogger<StartCheckoutCommandHandler>.Instance);
        }

        public List<string> Calls { get; } = [];
        public FakeTimeProvider Clock { get; }
        public FakeCartRepository Carts { get; }
        public FakeOrderGroupRepository OrderGroups { get; }
        public FakeIdentityCheckoutGateway Identity { get; }
        public AtomicInMemoryPricingGateway Pricing { get; }
        public FakeInventoryCheckoutGateway Inventory { get; }
        public FakePaymentsCheckoutGateway Payments { get; }
        public StartCheckoutCommandHandler Handler { get; }
        public Guid StoreId { get; }
        public Guid SkuId { get; }
        public Guid CouponId { get; }
        public Guid PromotionId { get; }

        public Guid SeedBuyerCart()
        {
            Guid buyerId = Guid.CreateVersion7();
            Cart cart = Cart.CreateForBuyer(buyerId, Clock).Value;
            Assert.True(cart.AddItem(SkuId, StoreId, Quantity.CreatePositive(1).Value, Clock).IsSuccess);
            Carts.Carts.Add(cart);
            return buyerId;
        }
    }

    private sealed class AtomicInMemoryPricingGateway(
        List<string> calls,
        TimeProvider clock,
        Guid storeId,
        Guid skuId,
        Guid couponId,
        Guid promotionId,
        int globalCouponCap,
        long totalPromoBudget) : IPricingCheckoutGateway
    {
        private readonly Lock _gate = new();
        private readonly Dictionary<Guid, Guid> _activeCouponByOrder = [];
        private readonly Dictionary<Guid, long> _activePromoByOrder = [];
        private int _usedCoupons;
        private long _spentPromo;

        public int ActiveCouponCount { get { lock (_gate) { return _usedCoupons; } } }
        public long SpentPromoBudget { get { lock (_gate) { return _spentPromo; } } }

        public Task<Result<PriceCartResultDto>> PriceCartAsync(PriceCartRequestDto request, CancellationToken cancellationToken)
        {
            lock (_gate) { calls.Add("PriceCart"); }
            PriceSnapshotDto snapshot = new(
                Guid.CreateVersion7(),
                clock.GetUtcNow(),
                "EGP",
                [new PriceSnapshotLineDto(skuId, storeId, "SKU-1", 1, 100_000, 100_000, 30_000, 70_000, 0.14m, 8_596, 0.10m, "EGP")],
                [new VendorShippingBreakdownDto(storeId, 5_000, "EGP")],
                100_000, 30_000, 70_000, 8_596, 5_000, 75_000,
                AppliedCouponId: couponId,
                AppliedCouponCode: "SAVE20",
                AppliedCouponDiscountMinorUnits: 20_000,
                AppliedPromotions: [new AppliedPromotionDiscountDto(promotionId, storeId, "Vendor Promo", 10_000, "EGP")]);

            return Task.FromResult(Result.Success(new PriceCartResultDto(true, snapshot, null, null, null)));
        }

        public Task<Result<RedeemCouponResultDto>> RedeemCouponAsync(RedeemCouponRequestDto request, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                calls.Add("RedeemCoupon");
                if (_usedCoupons >= globalCouponCap)
                {
                    return Task.FromResult(Result.Success(new RedeemCouponResultDto(
                        false, null, null, globalCouponCap, true, "Pricing.Coupon.Exhausted", "Coupon cap reached.")));
                }

                _usedCoupons++;
                Guid redemptionId = Guid.CreateVersion7();
                _activeCouponByOrder[request.OrderGroupId] = redemptionId;
                return Task.FromResult(Result.Success(new RedeemCouponResultDto(
                    true, redemptionId, _usedCoupons, globalCouponCap, _usedCoupons == globalCouponCap, null, null)));
            }
        }

        public Task<Result<RevertCouponRedemptionResultDto>> RevertCouponRedemptionAsync(
            RevertCouponRedemptionRequestDto request,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                calls.Add("RevertCouponRedemption");
                int reverted = 0;
                if (_activeCouponByOrder.Remove(request.OrderGroupId))
                {
                    _usedCoupons--;
                    reverted = 1;
                }

                return Task.FromResult(Result.Success(new RevertCouponRedemptionResultDto(reverted, 0)));
            }
        }

        public Task<Result<ReservePromotionBudgetsResultDto>> ReservePromotionBudgetsAsync(
            ReservePromotionBudgetsRequestDto request,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                calls.Add("ReservePromotionBudgets");
                long totalRequested = request.Lines.Sum(l => l.AmountMinorUnits);
                if (_spentPromo + totalRequested > totalPromoBudget)
                {
                    return Task.FromResult(Result.Success(new ReservePromotionBudgetsResultDto(
                        false, [], request.Lines[0].PromotionId, "Pricing.Promotion.BudgetExhausted", "Budget exhausted.")));
                }

                _spentPromo += totalRequested;
                _activePromoByOrder[request.OrderGroupId] = totalRequested;
                return Task.FromResult(Result.Success(new ReservePromotionBudgetsResultDto(
                    true, [Guid.CreateVersion7()], null, null, null)));
            }
        }

        public Task<Result<ReleasePromotionBudgetsResultDto>> ReleasePromotionBudgetsAsync(
            ReleasePromotionBudgetsRequestDto request,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                calls.Add("ReleasePromotionBudgets");
                int reverted = 0;
                if (_activePromoByOrder.Remove(request.OrderGroupId, out long amount))
                {
                    _spentPromo -= amount;
                    reverted = 1;
                }

                return Task.FromResult(Result.Success(new ReleasePromotionBudgetsResultDto(reverted)));
            }
        }
    }

    private sealed class FailingCommitOrderingUnitOfWork : IOrderingUnitOfWork
    {
        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IUnitOfWorkTransaction>(new FailingTx());

        private sealed class FailingTx : IUnitOfWorkTransaction
        {
            public Task CommitAsync(CancellationToken cancellationToken) =>
                throw new InvalidOperationException("Simulated PostgreSQL commit failure.");

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class InMemoryIdempotencyStore : IIdempotencyStore
    {
        public Task<IdempotencyEntry<TResponse>> TryBeginAsync<TResponse>(IdempotencyRequest request, CancellationToken cancellationToken)
            where TResponse : Result =>
            Task.FromResult(IdempotencyEntry.Started<TResponse>(Guid.CreateVersion7()));

        public Task CompleteAsync<TResponse>(IdempotencyRequest request, Guid reservationId, TResponse response, CancellationToken cancellationToken)
            where TResponse : Result =>
            Task.CompletedTask;

        public Task ReleaseAsync(IdempotencyRequest request, Guid reservationId, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
