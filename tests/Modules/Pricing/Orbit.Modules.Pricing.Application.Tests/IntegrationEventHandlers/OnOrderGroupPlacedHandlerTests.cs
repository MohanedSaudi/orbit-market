using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Application.Engine.PriceCart;
using Orbit.Modules.Pricing.Application.IntegrationEventHandlers;
using Orbit.Modules.Pricing.Application.PublicApi;
using Orbit.Modules.Pricing.Contracts;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Pricing.Domain.Discounts;
using Orbit.Modules.Pricing.Domain.Engine;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Promotions;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Pricing.Application.Tests.IntegrationEventHandlers;

public sealed class OnOrderGroupPlacedHandlerTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 7, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task OnOrderGroupPlaced_RedeemsCouponAndReservesPromotionBudgetsIdempotently()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        InMemoryCouponStore couponRepo = new();
        InMemoryPromotionStore promotionRepo = new();
        StubAtomicCounter counter = new();
        RecordingPricingOutbox outbox = new();

        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        CouponId couponId = CouponId.New(clock);
        PromotionId promoA = PromotionId.New(clock);
        PromotionId promoB = PromotionId.New(clock);

        counter.NextRedeemResult = AtomicCouponRedeemResult.Success(
            couponId,
            storeId,
            "SAVE20",
            usedCountAfter: 1,
            globalCap: 100,
            perUserUsedCountAfter: 1);

        counter.NextReservePromotionResult = AtomicPromotionBudgetReserveResult.Success(
        [
            new ReservedPromotionBudgetSnapshot(promoA, storeId, Money.FromMinorUnits(15_000, Currency.Egp).Value, 15_000, 100_000),
            new ReservedPromotionBudgetSnapshot(promoB, storeId, Money.FromMinorUnits(5_000, Currency.Egp).Value, 5_000, 50_000),
        ]);

        OnOrderGroupPlacedHandler handler = new(
            couponRepo,
            promotionRepo,
            counter,
            outbox,
            clock,
            NullLogger<OnOrderGroupPlacedHandler>.Instance);

        OrderGroupPlacedIntegrationEvent placedEvent = new(
            EventId: Guid.CreateVersion7(BaseTime),
            OccurredAt: BaseTime,
            OrderGroupId: orderGroupId,
            BuyerId: buyerId,
            PaymentIntentId: Guid.CreateVersion7(BaseTime),
            CouponCode: "SAVE20",
            GrandTotalMinorUnits: 165_000,
            CurrencyCode: "EGP",
            ReservationIds: [Guid.CreateVersion7(BaseTime)],
            SubOrderIds: [Guid.CreateVersion7(BaseTime)],
            AppliedCouponId: couponId.Value,
            AppliedCouponDiscountMinorUnits: 20_000,
            AppliedPromotions:
            [
                new OrderGroupAppliedPromotionItem(promoA.Value, storeId, 15_000, "EGP"),
                new OrderGroupAppliedPromotionItem(promoB.Value, storeId, 5_000, "EGP"),
            ]);

        // First delivery commits coupon redemption and promotion budget reservations.
        await handler.HandleAsync(CreateContext(placedEvent), ct);

        Assert.Equal(1, counter.RedeemCalls);
        Assert.Equal(1, counter.ReservePromotionCalls);
        CouponRedemption redemption = Assert.Single(couponRepo.Redemptions);
        Assert.Equal(couponId, redemption.CouponId);
        Assert.Equal(orderGroupId, redemption.OrderGroupId);
        Assert.Equal(20_000, redemption.DiscountAmount.MinorUnits);
        Assert.Equal(2, promotionRepo.BudgetUsages.Count);

        // Second delivery (replay with new EventId for same OrderGroupId) is completely idempotent.
        OrderGroupPlacedIntegrationEvent duplicateEvent = placedEvent with { EventId = Guid.CreateVersion7(BaseTime) };
        await handler.HandleAsync(CreateContext(duplicateEvent), ct);

        Assert.Equal(1, counter.RedeemCalls);
        Assert.Equal(1, counter.ReservePromotionCalls);
        Assert.Single(couponRepo.Redemptions);
        Assert.Equal(2, promotionRepo.BudgetUsages.Count);
    }

    [Fact]
    public async Task OnOrderGroupPlaced_WhenNoDiscountsOrRaceExhausted_CompletesWithoutThrowing_AndRejectsMalformedId()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        InMemoryCouponStore couponRepo = new();
        InMemoryPromotionStore promotionRepo = new();
        StubAtomicCounter counter = new()
        {
            NextRedeemResult = AtomicCouponRedeemResult.Failure(CouponErrors.Exhausted),
        };
        RecordingPricingOutbox outbox = new();

        OnOrderGroupPlacedHandler handler = new(
            couponRepo,
            promotionRepo,
            counter,
            outbox,
            clock,
            NullLogger<OnOrderGroupPlacedHandler>.Instance);

        // 1. Malformed event with empty OrderGroupId throws NonRetryableIntegrationEventException.
        OrderGroupPlacedIntegrationEvent malformed = new(
            Guid.CreateVersion7(BaseTime), BaseTime, Guid.Empty, Guid.CreateVersion7(BaseTime),
            null, null, 10_000, "EGP", [], []);
        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            handler.HandleAsync(CreateContext(malformed), ct));

        // 2. Event without coupon/promotions is a clean no-op.
        OrderGroupPlacedIntegrationEvent noPromo = new(
            Guid.CreateVersion7(BaseTime), BaseTime, Guid.CreateVersion7(BaseTime), Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime), null, 10_000, "EGP", [], []);
        await handler.HandleAsync(CreateContext(noPromo), ct);
        Assert.Equal(0, counter.RedeemCalls);
        Assert.Equal(0, counter.ReservePromotionCalls);

        // 3. Exhausted cap race logs & acknowledges rather than looping forever in DLQ.
        OrderGroupPlacedIntegrationEvent exhausted = new(
            Guid.CreateVersion7(BaseTime), BaseTime, Guid.CreateVersion7(BaseTime), Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime), "SAVE20", 180_000, "EGP", [], [],
            AppliedCouponId: Guid.CreateVersion7(BaseTime),
            AppliedCouponDiscountMinorUnits: 20_000,
            AppliedPromotions: [new OrderGroupAppliedPromotionItem(Guid.CreateVersion7(BaseTime), Guid.CreateVersion7(BaseTime), 5_000, "EGP")]);
        await handler.HandleAsync(CreateContext(exhausted), ct);
        Assert.Equal(1, counter.RedeemCalls);
        Assert.Equal(1, counter.ReservePromotionCalls);
        Assert.Empty(couponRepo.Redemptions);
        Assert.Empty(promotionRepo.BudgetUsages);
    }

    [Fact]
    public async Task PriceCart_EvaluatesCouponMinBasketRefusal_Capped20PercentProRata_AndActiveVendorPromotions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        InMemoryPriceListRepository priceLists = new();
        InMemoryCouponStore couponRepo = new();
        InMemoryPromotionStore promotionRepo = new();
        StubVendorsApi vendorsApi = new();
        PricingPolicyOptions options = new()
        {
            DefaultTaxRate = 0.14m,
            DefaultCommissionRate = 0.10m,
            DefaultFlatShippingFeeMinorUnits = 5_000,
        };

        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid categoryId = Guid.CreateVersion7(BaseTime);
        SkuId skuSmall = SkuId.From(Guid.CreateVersion7(BaseTime));
        SkuId skuA = SkuId.From(Guid.CreateVersion7(BaseTime));
        SkuId skuB = SkuId.From(Guid.CreateVersion7(BaseTime));

        PriceList list = PriceList.CreateDefault(storeId, Money.FromMinorUnits(5_000, Currency.Egp).Value, clock).Value;
        Assert.True(list.EnsureDefaultEntry(skuSmall, categoryId, "SKU-400", 0.14m, clock).IsSuccess);
        Assert.True(list.SetPrice(skuSmall, Money.FromMinorUnits(40_000, Currency.Egp).Value, null, clock).IsSuccess);
        Assert.True(list.EnsureDefaultEntry(skuA, categoryId, "SKU-1200", 0.14m, clock).IsSuccess);
        Assert.True(list.SetPrice(skuA, Money.FromMinorUnits(120_000, Currency.Egp).Value, null, clock).IsSuccess);
        Assert.True(list.EnsureDefaultEntry(skuB, categoryId, "SKU-800", 0.14m, clock).IsSuccess);
        Assert.True(list.SetPrice(skuB, Money.FromMinorUnits(80_000, Currency.Egp).Value, null, clock).IsSuccess);
        priceLists.Add(list);

        DateRange activeWindow = DateRange.Create(BaseTime.AddHours(-1), BaseTime.AddHours(24)).Value;
        Coupon save20 = Coupon.CreatePercentage(
            storeId,
            "SAVE20",
            percentage: 20m,
            maxDiscount: Money.FromMinorUnits(20_000, Currency.Egp).Value,
            minimumBasket: Money.FromMinorUnits(50_000, Currency.Egp).Value,
            cap: CouponCap.Create(globalCap: 100, perUserLimit: 1).Value,
            effectiveWindow: activeWindow,
            timeProvider: clock,
            isStackable: true).Value;
        couponRepo.Add(save20);

        await using ServiceProvider provider = BuildServiceProvider(priceLists, couponRepo, promotionRepo, vendorsApi, options, clock);
        IPricingApi pricingApi = provider.GetRequiredService<IPricingApi>();

        // 1. Basket 400 < 500 min basket => structured refusal error.
        PriceCartResultDto belowMin = await pricingApi.PriceCartAsync(
            new PriceCartRequestDto(
                Guid.CreateVersion7(BaseTime),
                Guid.CreateVersion7(BaseTime),
                [new PriceCartLineRequestDto(skuSmall.Value, 1)],
                CouponCode: "save20"),
            ct);

        Assert.False(belowMin.Succeeded);
        Assert.Equal(PricingEngineErrors.CouponMinimumBasketNotMet.Code, belowMin.ErrorCode);
        Assert.Equal("Validation", belowMin.ErrorType);

        // 2. Basket 2000 (1200 + 800) with 20%-off capped at 200 => exact 200 pro-rata (120 + 80).
        PriceCartResultDto capped = await pricingApi.PriceCartAsync(
            new PriceCartRequestDto(
                Guid.CreateVersion7(BaseTime),
                Guid.CreateVersion7(BaseTime),
                [
                    new PriceCartLineRequestDto(skuA.Value, 1),
                    new PriceCartLineRequestDto(skuB.Value, 1),
                ],
                CouponCode: "SAVE20"),
            ct);

        Assert.True(capped.Succeeded);
        Assert.NotNull(capped.Snapshot);
        Assert.Equal(200_000, capped.Snapshot.TotalGrossMinorUnits);
        Assert.Equal(20_000, capped.Snapshot.TotalDiscountMinorUnits);
        Assert.Equal(180_000, capped.Snapshot.TotalNetMinorUnits);
        Assert.Equal(12_000, capped.Snapshot.Lines.Single(l => l.SkuId == skuA.Value).DiscountAmountMinorUnits);
        Assert.Equal(8_000, capped.Snapshot.Lines.Single(l => l.SkuId == skuB.Value).DiscountAmountMinorUnits);
        Assert.Equal(save20.Id.Value, capped.Snapshot.AppliedCouponId);
        Assert.Equal("SAVE20", capped.Snapshot.AppliedCouponCode);
        Assert.Equal(20_000, capped.Snapshot.AppliedCouponDiscountMinorUnits);

        // 3. Unknown coupon code => NotFound error.
        PriceCartResultDto unknown = await pricingApi.PriceCartAsync(
            new PriceCartRequestDto(null, null, [new PriceCartLineRequestDto(skuA.Value, 1)], CouponCode: "NOPE"),
            ct);
        Assert.False(unknown.Succeeded);
        Assert.Equal(CouponErrors.NotFound.Code, unknown.ErrorCode);
        Assert.Equal("NotFound", unknown.ErrorType);

        // 4. Active vendor promotion stacks with SAVE20 and populates AppliedPromotions.
        PromotionRule tenPercentRule = PromotionRule.CreatePercentage(
            10m, maxDiscount: null, minimumBasket: null, Currency.Egp, DiscountFunding.Vendor, [skuA.Value]).Value;
        Promotion promo = Promotion.Create(
            storeId,
            "10% off SKU-A",
            PromotionStage.Item,
            PromotionStackingGroup.Exclusive,
            priority: 10,
            activeWindow,
            PromotionBudget.Create(Money.FromMinorUnits(500_000, Currency.Egp).Value, Currency.Egp).Value,
            allowsCouponStacking: true,
            clock,
            tenPercentRule).Value;
        promotionRepo.Add(promo);

        PriceCartResultDto stacked = await pricingApi.PriceCartAsync(
            new PriceCartRequestDto(
                Guid.CreateVersion7(BaseTime),
                Guid.CreateVersion7(BaseTime),
                [
                    new PriceCartLineRequestDto(skuA.Value, 1),
                    new PriceCartLineRequestDto(skuB.Value, 1),
                ],
                CouponCode: "SAVE20"),
            ct);

        Assert.True(stacked.Succeeded);
        Assert.NotNull(stacked.Snapshot);
        // 10% off 120_000 = 12_000 promo discount -> remaining subtotal 188_000 -> 20% coupon capped at 20_000 -> total discount 32_000.
        Assert.Equal(32_000, stacked.Snapshot.TotalDiscountMinorUnits);
        Assert.Equal(168_000, stacked.Snapshot.TotalNetMinorUnits);
        Assert.Equal(save20.Id.Value, stacked.Snapshot.AppliedCouponId);
        Assert.NotNull(stacked.Snapshot.AppliedPromotions);
        AppliedPromotionDiscountDto appliedPromo = Assert.Single(stacked.Snapshot.AppliedPromotions);
        Assert.Equal(promo.Id.Value, appliedPromo.PromotionId);
        Assert.Equal(12_000, appliedPromo.DiscountAmountMinorUnits);
    }

    private static ServiceProvider BuildServiceProvider(
        IPriceListRepository priceLists,
        ICouponRepository coupons,
        IPromotionRepository promotions,
        IVendorsApi vendorsApi,
        PricingPolicyOptions options,
        TimeProvider clock)
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton(clock);
        services.AddSingleton(options);
        services.AddSingleton(priceLists);
        services.AddSingleton(coupons);
        services.AddSingleton(promotions);
        services.AddSingleton(vendorsApi);
        services.AddScoped<IPricingUnitOfWork, FakePricingUnitOfWork>();
        services.AddModuleUnitOfWork<IPricingUnitOfWork, IPricingUnitOfWork>();
        services.AddScoped<IPricingApi, PricingApi>();
        services.AddOrbitDispatcher(cfg =>
            cfg.RegisterServicesFromAssemblyContaining<PriceCartCommandHandler>());
        return services.BuildServiceProvider();
    }

    private static ConsumeContext<OrderGroupPlacedIntegrationEvent> CreateContext(OrderGroupPlacedIntegrationEvent message) =>
        new(
            Message: message,
            EventId: message.EventId,
            EventType: OrderingEventTypes.OrderGroupPlaced,
            Version: 1,
            OccurredAt: message.OccurredAt,
            AggregateId: message.OrderGroupId.ToString("D"),
            AggregateVersion: 1,
            CorrelationId: null,
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);

    private sealed class InMemoryCouponStore : ICouponRepository
    {
        private readonly List<Coupon> _coupons = [];
        private readonly List<CouponRedemption> _redemptions = [];

        public IReadOnlyList<CouponRedemption> Redemptions => _redemptions;

        public Task<Coupon?> GetByIdAsync(CouponId couponId, CancellationToken cancellationToken) =>
            Task.FromResult(_coupons.FirstOrDefault(c => c.Id == couponId));

        public Task<Coupon?> GetByCodeAsync(Guid storeId, string normalizedCode, CancellationToken cancellationToken) =>
            Task.FromResult(_coupons.FirstOrDefault(c => c.StoreId == storeId && c.Code == normalizedCode));

        public void Add(Coupon coupon) => _coupons.Add(coupon);

        public Task<CouponRedemption?> GetRedemptionByIdAsync(CouponRedemptionId redemptionId, CancellationToken cancellationToken) =>
            Task.FromResult(_redemptions.FirstOrDefault(r => r.Id == redemptionId));

        public Task<CouponRedemption?> GetRedemptionByOrderGroupAsync(CouponId couponId, Guid orderGroupId, CancellationToken cancellationToken) =>
            Task.FromResult(_redemptions.FirstOrDefault(r => r.CouponId == couponId && r.OrderGroupId == orderGroupId));

        public Task<IReadOnlyList<CouponRedemption>> GetActiveRedemptionsByOrderGroupAsync(Guid orderGroupId, Guid? storeId, CancellationToken cancellationToken)
        {
            IReadOnlyList<CouponRedemption> matches =
            [
                .. _redemptions.Where(r =>
                    r.OrderGroupId == orderGroupId
                    && r.Status == CouponRedemptionStatus.Redeemed
                    && (!storeId.HasValue || r.StoreId == storeId.Value)),
            ];
            return Task.FromResult(matches);
        }

        public void AddRedemption(CouponRedemption redemption) => _redemptions.Add(redemption);
    }

    private sealed class InMemoryPromotionStore : IPromotionRepository
    {
        private readonly List<Promotion> _promotions = [];
        private readonly List<PromotionBudgetUsage> _usages = [];

        public List<PromotionBudgetUsage> BudgetUsages => _usages;

        public Task<Promotion?> GetByIdAsync(PromotionId promotionId, CancellationToken cancellationToken) =>
            Task.FromResult(_promotions.FirstOrDefault(p => p.Id == promotionId));

        public void Add(Promotion promotion) => _promotions.Add(promotion);

        public Task<IReadOnlyList<Promotion>> GetActiveByStoreIdsAsync(
            IReadOnlyCollection<Guid> storeIds,
            DateTimeOffset asOfUtc,
            CancellationToken cancellationToken)
        {
            HashSet<Guid> lookup = [.. storeIds];
            IReadOnlyList<Promotion> matches =
            [
                .. _promotions.Where(p =>
                    lookup.Contains(p.StoreId)
                    && p.IsActive
                    && !p.ExpiredAt.HasValue
                    && p.IsEffectiveAt(asOfUtc)),
            ];
            return Task.FromResult(matches);
        }

        public Task<IReadOnlyList<Promotion>> GetExpiredActiveAsync(DateTimeOffset asOfUtc, int batchSize, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Promotion>>([]);

        public Task<PlatformCampaign?> GetPlatformCampaignByIdAsync(PlatformCampaignId campaignId, CancellationToken cancellationToken) =>
            Task.FromResult<PlatformCampaign?>(null);

        public void AddPlatformCampaign(PlatformCampaign campaign) { }

        public Task<bool> HasStoreOptInForCampaignAsync(PlatformCampaignId campaignId, Guid storeId, CancellationToken cancellationToken) =>
            Task.FromResult(false);

        public Task<IReadOnlyList<PromotionBudgetUsage>> GetActiveBudgetUsagesByOrderGroupAsync(Guid orderGroupId, Guid? storeId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PromotionBudgetUsage>>([]);

        public Task<bool> HasBudgetUsageForOrderGroupAsync(Guid orderGroupId, IReadOnlyCollection<PromotionId> promotionIds, CancellationToken cancellationToken)
        {
            HashSet<PromotionId> ids = [.. promotionIds];
            return Task.FromResult(_usages.Any(u => u.OrderGroupId == orderGroupId && ids.Contains(u.PromotionId)));
        }

        public void AddBudgetUsage(PromotionBudgetUsage usage) => _usages.Add(usage);
    }

    private sealed class StubAtomicCounter : IAtomicCouponCounter
    {
        public int RedeemCalls { get; private set; }

        public int ReservePromotionCalls { get; private set; }

        public AtomicCouponRedeemResult? NextRedeemResult { get; set; }

        public AtomicPromotionBudgetReserveResult? NextReservePromotionResult { get; set; }

        public Task<AtomicCouponRedeemResult> TryRedeemCouponAsync(CouponId couponId, Guid buyerId, CancellationToken cancellationToken)
        {
            RedeemCalls++;
            return Task.FromResult(NextRedeemResult ?? AtomicCouponRedeemResult.Failure(CouponErrors.Exhausted));
        }

        public Task<Result> TryRevertCouponAsync(CouponId couponId, Guid buyerId, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success());

        public Task<AtomicPromotionBudgetReserveResult> TryReservePromotionBudgetsAsync(
            IReadOnlyCollection<AtomicPromotionBudgetRequest> lines,
            CancellationToken cancellationToken)
        {
            ReservePromotionCalls++;
            return Task.FromResult(NextReservePromotionResult
                ?? AtomicPromotionBudgetReserveResult.Failure(lines.First().PromotionId, PromotionErrors.BudgetExhausted));
        }

        public Task<Result> TryRevertPromotionBudgetsAsync(
            IReadOnlyCollection<AtomicPromotionBudgetRequest> lines,
            CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success());
    }
}
