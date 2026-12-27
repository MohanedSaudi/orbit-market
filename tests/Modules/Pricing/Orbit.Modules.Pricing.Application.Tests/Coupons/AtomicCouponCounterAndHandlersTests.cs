using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Application.Coupons.DomainEventHandlers;
using Orbit.Modules.Pricing.Application.Coupons.RedeemCoupon;
using Orbit.Modules.Pricing.Application.Coupons.RevertCouponRedemption;
using Orbit.Modules.Pricing.Application.IntegrationEventHandlers;
using Orbit.Modules.Pricing.Application.Promotions.ReservePromotionBudgets;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Pricing.Domain.Coupons.Events;
using Orbit.Modules.Pricing.Domain.Promotions;
using Orbit.Modules.Pricing.Infrastructure.Coupons;

namespace Orbit.Modules.Pricing.Application.Tests.Coupons;

public sealed class AtomicCouponCounterAndHandlersTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 7, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AtomicCouponCounter_Redeem_EnforcesLockOrderAndFlagsExactExhaustion()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeAtomicCouponSqlSession sql = new() { HasActiveTransaction = true };
        CouponId couponId = CouponId.New(clock);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);

        sql.UpsertPerUserHandler = (_, _, _, _) => 1;
        sql.ConditionalRedeemHandler = (_, _, _) => new AtomicCouponRedeemSqlRow
        {
            CouponId = couponId.Value,
            StoreId = storeId,
            Code = "SAVE20",
            UsedCount = 1000,
            GlobalCap = 1000,
            PerUserLimit = 1,
        };

        AtomicCouponCounter counter = new(sql, clock, NullLogger<AtomicCouponCounter>.Instance);

        AtomicCouponRedeemResult result = await counter.TryRedeemCouponAsync(couponId, buyerId, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.True(result.JustExhausted);
        Assert.Equal(1000, result.UsedCountAfter);
        Assert.Equal(1000, result.GlobalCap);
        Assert.Equal(1, result.PerUserUsedCountAfter);
        Assert.Equal(
            ["savepoint:create:orbit_redeem_coupon", "upsert_user_usage", "redeem_coupon", "savepoint:release:orbit_redeem_coupon"],
            sql.Operations);
        Assert.Contains("ON CONFLICT (coupon_id, buyer_id) DO UPDATE", AtomicCouponCounter.UpsertPerUserUsageSql, StringComparison.Ordinal);
        Assert.Contains("used_count < global_cap", AtomicCouponCounter.ConditionalRedeemCouponSql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AtomicCouponCounter_Redeem_WhenPerUserLimitReached_RollsBackWithoutTouchingGlobalCap()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeAtomicCouponSqlSession sql = new() { HasActiveTransaction = true };
        CouponId couponId = CouponId.New(clock);
        Guid buyerId = Guid.CreateVersion7(BaseTime);

        sql.UpsertPerUserHandler = (_, _, _, _) => null;
        sql.CouponDiagnosticHandler = (_, _, _) => new CouponDiagnosticSqlRow
        {
            IsActive = true,
            StartsAt = BaseTime.AddHours(-1),
            EndsAt = BaseTime.AddHours(2),
            UsedCount = 10,
            GlobalCap = 100,
            PerUserLimit = 1,
            BuyerUsedCount = 1,
        };

        AtomicCouponCounter counter = new(sql, clock, NullLogger<AtomicCouponCounter>.Instance);

        AtomicCouponRedeemResult result = await counter.TryRedeemCouponAsync(couponId, buyerId, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(CouponErrors.PerUserLimitReached, result.Error);
        Assert.DoesNotContain("redeem_coupon", sql.Operations);
        Assert.Contains("savepoint:rollback:orbit_redeem_coupon", sql.Operations);
    }

    [Fact]
    public async Task AtomicCouponCounter_Redeem_WhenGlobalCapExhausted_RollsBackPerUserIncrement()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeAtomicCouponSqlSession sql = new() { HasActiveTransaction = true };
        CouponId couponId = CouponId.New(clock);
        Guid buyerId = Guid.CreateVersion7(BaseTime);

        sql.UpsertPerUserHandler = (_, _, _, _) => 1;
        sql.ConditionalRedeemHandler = (_, _, _) => null;
        sql.CouponDiagnosticHandler = (_, _, _) => new CouponDiagnosticSqlRow
        {
            IsActive = true,
            StartsAt = BaseTime.AddHours(-1),
            EndsAt = BaseTime.AddHours(2),
            UsedCount = 1000,
            GlobalCap = 1000,
            PerUserLimit = 1,
            BuyerUsedCount = 0,
        };

        AtomicCouponCounter counter = new(sql, clock, NullLogger<AtomicCouponCounter>.Instance);

        AtomicCouponRedeemResult result = await counter.TryRedeemCouponAsync(couponId, buyerId, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(CouponErrors.Exhausted, result.Error);
        Assert.Equal(
            [
                "savepoint:create:orbit_redeem_coupon",
                "upsert_user_usage",
                "redeem_coupon",
                "savepoint:rollback:orbit_redeem_coupon",
                "savepoint:release:orbit_redeem_coupon",
                "diag_coupon",
            ],
            sql.Operations);
    }

    [Fact]
    public async Task AtomicCouponCounter_PromotionBudgets_SortsByPromotionIdAscAndRollsBackOnPartialBudgetExhaustion()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeAtomicCouponSqlSession sql = new() { HasActiveTransaction = true };
        PromotionId lowId = PromotionId.From(Guid.Parse("00000000-0000-7000-8000-000000000001"));
        PromotionId highId = PromotionId.From(Guid.Parse("ffffffff-ffff-7000-8000-ffffffffffff"));
        Guid storeId = Guid.CreateVersion7(BaseTime);
        List<Guid> attemptedOrder = [];

        sql.ReservePromotionBudgetHandler = (_, promoId, amount, currency, _) =>
        {
            attemptedOrder.Add(promoId);
            if (promoId == lowId.Value)
            {
                return new AtomicPromotionBudgetSqlRow
                {
                    PromotionId = promoId,
                    StoreId = storeId,
                    SpentBudgetMinorUnits = amount,
                    TotalBudgetMinorUnits = 100000,
                    BudgetCurrency = currency,
                };
            }

            return null;
        };

        sql.PromotionDiagnosticHandler = (_, _) => new PromotionBudgetDiagnosticSqlRow
        {
            IsActive = true,
            StartsAt = BaseTime.AddHours(-1),
            EndsAt = BaseTime.AddHours(1),
            SpentBudgetMinorUnits = 95000,
            TotalBudgetMinorUnits = 100000,
            BudgetCurrency = "EGP",
        };

        AtomicCouponCounter counter = new(sql, clock, NullLogger<AtomicCouponCounter>.Instance);

        AtomicPromotionBudgetReserveResult result = await counter.TryReservePromotionBudgetsAsync(
            [
                new AtomicPromotionBudgetRequest(highId, Money.FromMinorUnits(10000, Currency.Egp).Value),
                new AtomicPromotionBudgetRequest(lowId, Money.FromMinorUnits(5000, Currency.Egp).Value),
            ],
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(highId, result.FailedPromotionId);
        Assert.Equal(PromotionErrors.BudgetExhausted, result.Error);
        Assert.Equal([lowId.Value, highId.Value], attemptedOrder);
        Assert.Contains("savepoint:rollback:orbit_reserve_promo_budget", sql.Operations);
    }

    [Fact]
    public async Task AtomicCouponCounter_RevertCoupon_FollowsCanonicalUserThenCouponLockOrder()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeAtomicCouponSqlSession sql = new();
        CouponId couponId = CouponId.New(clock);
        Guid buyerId = Guid.CreateVersion7(BaseTime);

        AtomicCouponCounter counter = new(sql, clock, NullLogger<AtomicCouponCounter>.Instance);

        Result result = await counter.TryRevertCouponAsync(couponId, buyerId, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(["revert_user_usage", "revert_coupon"], sql.Operations);
    }

    [Fact]
    public async Task RedeemCouponCommandHandler_PersistsRedemptionAndEnqueuesExhaustedEventAtGlobalCap()
    {
        FakeTimeProvider clock = new(BaseTime);
        InMemoryCouponRepository couponRepo = new();
        StubAtomicCouponCounter counter = new();
        RecordingPricingOutbox outbox = new();
        CouponId couponId = CouponId.New(clock);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);
        Guid orderGroupId = Guid.CreateVersion7(BaseTime);

        counter.NextRedeemResult = AtomicCouponRedeemResult.Success(
            couponId,
            storeId,
            "SAVE20",
            usedCountAfter: 1000,
            globalCap: 1000,
            perUserUsedCountAfter: 1);

        RedeemCouponCommandHandler handler = new(
            couponRepo,
            counter,
            outbox,
            clock,
            NullLogger<RedeemCouponCommandHandler>.Instance);

        Result<RedeemCouponResultDto> result = await handler.HandleAsync(
            new RedeemCouponCommand(couponId.Value, buyerId, orderGroupId, 20000, "EGP"),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Succeeded);
        Assert.True(result.Value.Exhausted);
        Assert.Single(couponRepo.Redemptions);

        EnqueuedOutboxMessage exhaustedMsg = Assert.Single(outbox.Messages);
        Assert.Equal(PricingEventTypes.CouponExhausted, exhaustedMsg.EventType);
        CouponExhaustedIntegrationEvent payload = Assert.IsType<CouponExhaustedIntegrationEvent>(exhaustedMsg.Payload);
        Assert.Equal(1000, payload.GlobalCap);
        Assert.Equal(1000, payload.UsedCount);

        // Duplicate OrderGroupId returns Conflict without touching atomic counter again.
        Result<RedeemCouponResultDto> duplicate = await handler.HandleAsync(
            new RedeemCouponCommand(couponId.Value, buyerId, orderGroupId, 20000, "EGP"),
            CancellationToken.None);

        Assert.True(duplicate.IsFailure);
        Assert.Equal(CouponErrors.RedemptionAlreadyExists, duplicate.Error);
        Assert.Equal(1, counter.RedeemCalls);
    }

    [Fact]
    public async Task OnOrderCancelled_RevertsOnlyCancelledStoreCouponAndPromotionBudget()
    {
        FakeTimeProvider clock = new(BaseTime);
        InMemoryCouponRepository couponRepo = new();
        InMemoryPromotionRepository promoRepo = new();
        StubAtomicCouponCounter counter = new();

        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);
        Guid storeA = Guid.CreateVersion7(BaseTime);
        Guid storeB = Guid.CreateVersion7(BaseTime);

        CouponRedemption redemptionA = CouponRedemption.Create(
            CouponId.New(clock), storeA, "STOREA10", buyerId, orderGroupId, Money.FromMinorUnits(10000, Currency.Egp).Value, clock).Value;
        couponRepo.AddRedemption(redemptionA);

        PromotionBudgetUsage usageB = PromotionBudgetUsage.Create(
            PromotionId.New(clock), storeB, orderGroupId, buyerId, Money.FromMinorUnits(25000, Currency.Egp).Value, clock).Value;
        promoRepo.AddBudgetUsage(usageB);

        OnOrderCancelledHandler handler = new(
            couponRepo,
            promoRepo,
            counter,
            clock,
            NullLogger<RevertCouponRedemptionCommandHandler>.Instance);

        OrderCancelledIntegrationEvent evt = new(
            Guid.CreateVersion7(BaseTime),
            BaseTime,
            Guid.CreateVersion7(BaseTime),
            orderGroupId,
            buyerId,
            storeB,
            RefundableMinorUnits: 50000,
            CurrencyCode: "EGP",
            Reason: "Vendor out of stock");

        await handler.HandleAsync(CreateConsumeContext(evt), CancellationToken.None);

        Assert.Equal(CouponRedemptionStatus.Redeemed, redemptionA.Status);
        Assert.Equal(0, counter.RevertCouponCalls);
        Assert.Equal(PromotionBudgetUsageStatus.Reverted, usageB.Status);
        Assert.Equal(1, counter.RevertPromotionBudgetCalls);
    }

    [Fact]
    public async Task OnPaymentFailed_FollowedByOnOrderGroupRejected_RevertsOnceIdempotently()
    {
        FakeTimeProvider clock = new(BaseTime);
        InMemoryCouponRepository couponRepo = new();
        InMemoryPromotionRepository promoRepo = new();
        StubAtomicCouponCounter counter = new();

        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);

        CouponRedemption redemption = CouponRedemption.Create(
            CouponId.New(clock), storeId, "SAVE20", buyerId, orderGroupId, Money.FromMinorUnits(20000, Currency.Egp).Value, clock).Value;
        couponRepo.AddRedemption(redemption);

        PromotionBudgetUsage usage = PromotionBudgetUsage.Create(
            PromotionId.New(clock), storeId, orderGroupId, buyerId, Money.FromMinorUnits(15000, Currency.Egp).Value, clock).Value;
        promoRepo.AddBudgetUsage(usage);

        OnPaymentFailedHandler paymentFailedHandler = new(
            couponRepo, promoRepo, counter, clock, NullLogger<RevertCouponRedemptionCommandHandler>.Instance);
        OnOrderGroupRejectedHandler rejectedHandler = new(
            couponRepo, promoRepo, counter, clock, NullLogger<RevertCouponRedemptionCommandHandler>.Instance);

        await paymentFailedHandler.HandleAsync(
            CreateConsumeContext(new PaymentFailedIntegrationEvent(
                Guid.CreateVersion7(BaseTime), BaseTime, Guid.CreateVersion7(BaseTime), orderGroupId, buyerId, "Card declined", "Paymob", null)),
            CancellationToken.None);

        await rejectedHandler.HandleAsync(
            CreateConsumeContext(new OrderGroupRejectedIntegrationEvent(
                Guid.CreateVersion7(BaseTime), BaseTime, orderGroupId, buyerId, IsExpired: false, Reason: "Payment failed")),
            CancellationToken.None);

        Assert.Equal(CouponRedemptionStatus.Reverted, redemption.Status);
        Assert.Equal(PromotionBudgetUsageStatus.Reverted, usage.Status);
        Assert.Equal(1, counter.RevertCouponCalls);
        Assert.Equal(1, counter.RevertPromotionBudgetCalls);
    }

    [Fact]
    public async Task DomainEventHandlers_EnqueueStableCouponIntegrationEvents()
    {
        FakeTimeProvider clock = new(BaseTime);
        RecordingPricingOutbox outbox = new();
        CouponRedemption redemption = CouponRedemption.Create(
            CouponId.New(clock),
            Guid.CreateVersion7(BaseTime),
            "SAVE20",
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            Money.FromMinorUnits(20000, Currency.Egp).Value,
            clock).Value;

        CouponRedeemedDomainEvent redeemedEvt = Assert.Single(redemption.DomainEvents.OfType<CouponRedeemedDomainEvent>());
        await new CouponRedeemedDomainEventHandler(outbox)
            .HandleAsync(new DomainEventNotification<CouponRedeemedDomainEvent>(redeemedEvt), CancellationToken.None);

        redemption.ClearDomainEvents();
        Assert.True(redemption.Revert("PaymentFailed", clock).IsSuccess);
        CouponRedemptionRevertedDomainEvent revertedEvt =
            Assert.Single(redemption.DomainEvents.OfType<CouponRedemptionRevertedDomainEvent>());
        await new CouponRedemptionRevertedDomainEventHandler(outbox)
            .HandleAsync(new DomainEventNotification<CouponRedemptionRevertedDomainEvent>(revertedEvt), CancellationToken.None);

        Assert.Equal(2, outbox.Messages.Count);
        Assert.Equal(PricingEventTypes.CouponRedeemed, outbox.Messages[0].EventType);
        Assert.Equal(PricingEventTypes.CouponRedemptionReverted, outbox.Messages[1].EventType);
    }

    [Fact]
    public async Task ReservePromotionBudgetsCommandHandler_PersistsUsagesAndRejectsDuplicateOrderGroup()
    {
        FakeTimeProvider clock = new(BaseTime);
        InMemoryPromotionRepository promoRepo = new();
        StubAtomicCouponCounter counter = new();
        PromotionId promoId = PromotionId.New(clock);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);

        counter.NextReservePromotionResult = AtomicPromotionBudgetReserveResult.Success(
        [
            new ReservedPromotionBudgetSnapshot(
                promoId, storeId, Money.FromMinorUnits(25000, Currency.Egp).Value, 25000, 100000),
        ]);

        ReservePromotionBudgetsCommandHandler handler = new(promoRepo, counter, clock);
        ReservePromotionBudgetsCommand command = new(
            orderGroupId,
            buyerId,
            [new PromotionBudgetLineDto(promoId.Value, 25000, "EGP")]);

        Result<ReservePromotionBudgetsResultDto> result = await handler.HandleAsync(command, CancellationToken.None);
        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Succeeded);
        Assert.Single(result.Value.UsageIds);
        Assert.Single(promoRepo.BudgetUsages);

        Result<ReservePromotionBudgetsResultDto> duplicate = await handler.HandleAsync(command, CancellationToken.None);
        Assert.True(duplicate.IsFailure);
        Assert.Equal(PromotionErrors.UsageAlreadyExists, duplicate.Error);
    }

    [Fact]
    public async Task ReservePromotionBudgetsCommandHandler_WhenBudgetJustExhausted_EnqueuesPromotionBudgetExhaustedEvent()
    {
        FakeTimeProvider clock = new(BaseTime);
        InMemoryPromotionRepository promoRepo = new();
        StubAtomicCouponCounter counter = new();
        RecordingPricingOutbox outbox = new();
        PromotionId promoId = PromotionId.New(clock);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);

        counter.NextReservePromotionResult = AtomicPromotionBudgetReserveResult.Success(
        [
            new ReservedPromotionBudgetSnapshot(
                promoId, storeId, Money.FromMinorUnits(100_000, Currency.Egp).Value, 100_000, 100_000),
        ]);

        ReservePromotionBudgetsCommandHandler handler = new(promoRepo, counter, clock, outbox);
        Result<ReservePromotionBudgetsResultDto> result = await handler.HandleAsync(
            new ReservePromotionBudgetsCommand(orderGroupId, buyerId, [new PromotionBudgetLineDto(promoId.Value, 100_000, "EGP")]),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Succeeded);
        EnqueuedOutboxMessage exhaustedMsg = Assert.Single(outbox.Messages);
        Assert.Equal(PricingEventTypes.PromotionBudgetExhausted, exhaustedMsg.EventType);
        PromotionBudgetExhaustedIntegrationEvent payload = Assert.IsType<PromotionBudgetExhaustedIntegrationEvent>(exhaustedMsg.Payload);
        Assert.Equal(promoId.Value, payload.PromotionId);
        Assert.Equal(storeId, payload.StoreId);
        Assert.Equal(100_000, payload.TotalBudgetMinorUnits);
        Assert.Equal(100_000, payload.SpentBudgetMinorUnits);
        Assert.Equal("EGP", payload.CurrencyCode);
    }

    [Fact]
    public async Task RevertCouponRedemptionCommandHandler_WhenPromotionBudgetsOnly_RevertsOnlyPromotionsAndKeepsCoupon()
    {
        FakeTimeProvider clock = new(BaseTime);
        InMemoryCouponRepository couponRepo = new();
        InMemoryPromotionRepository promoRepo = new();
        StubAtomicCouponCounter counter = new();
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);

        CouponRedemption redemption = CouponRedemption.Create(
            CouponId.New(clock), storeId, "SAVE20", buyerId, orderGroupId,
            Money.FromMinorUnits(20_000, Currency.Egp).Value, clock).Value;
        couponRepo.AddRedemption(redemption);

        PromotionBudgetUsage usage = PromotionBudgetUsage.Create(
            PromotionId.New(clock), storeId, orderGroupId, buyerId,
            Money.FromMinorUnits(10_000, Currency.Egp).Value, clock).Value;
        promoRepo.AddBudgetUsage(usage);

        RevertCouponRedemptionCommandHandler handler = new(
            couponRepo, promoRepo, counter, clock, NullLogger<RevertCouponRedemptionCommandHandler>.Instance);

        Result<RevertCouponRedemptionResultDto> result = await handler.HandleAsync(
            new RevertCouponRedemptionCommand(orderGroupId, "CheckoutFailed", StoreId: null, RedemptionId: null, PromotionBudgetsOnly: true),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, result.Value.RevertedCouponCount);
        Assert.Equal(1, result.Value.RevertedPromotionBudgetCount);
        Assert.Equal(CouponRedemptionStatus.Redeemed, redemption.Status);
        Assert.Equal(PromotionBudgetUsageStatus.Reverted, usage.Status);
    }

    private static ConsumeContext<T> CreateConsumeContext<T>(T message)
        where T : class =>
        new(
            Message: message,
            EventId: Guid.CreateVersion7(BaseTime),
            EventType: typeof(T).Name,
            Version: 1,
            OccurredAt: BaseTime,
            AggregateId: Guid.CreateVersion7(BaseTime).ToString("D"),
            AggregateVersion: 1,
            CorrelationId: null,
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);

    private sealed class FakeAtomicCouponSqlSession : IAtomicCouponSqlSession
    {
        public bool HasActiveTransaction { get; set; }

        public List<string> Operations { get; } = [];

        public Func<string, Guid, Guid, DateTimeOffset, int?>? UpsertPerUserHandler { get; set; }

        public Func<string, Guid, DateTimeOffset, AtomicCouponRedeemSqlRow?>? ConditionalRedeemHandler { get; set; }

        public Func<string, Guid, Guid, CouponDiagnosticSqlRow?>? CouponDiagnosticHandler { get; set; }

        public Func<string, Guid, long, string, DateTimeOffset, AtomicPromotionBudgetSqlRow?>? ReservePromotionBudgetHandler { get; set; }

        public Func<string, Guid, PromotionBudgetDiagnosticSqlRow?>? PromotionDiagnosticHandler { get; set; }

        public Task CreateSavepointAsync(string name, CancellationToken cancellationToken)
        {
            Operations.Add($"savepoint:create:{name}");
            return Task.CompletedTask;
        }

        public Task RollbackToSavepointAsync(string name, CancellationToken cancellationToken)
        {
            Operations.Add($"savepoint:rollback:{name}");
            return Task.CompletedTask;
        }

        public Task ReleaseSavepointAsync(string name, CancellationToken cancellationToken)
        {
            Operations.Add($"savepoint:release:{name}");
            return Task.CompletedTask;
        }

        public Task<int?> ExecuteUpsertPerUserUsageAsync(string sql, Guid couponId, Guid buyerId, DateTimeOffset updatedAt, CancellationToken cancellationToken)
        {
            Operations.Add("upsert_user_usage");
            return Task.FromResult(UpsertPerUserHandler?.Invoke(sql, couponId, buyerId, updatedAt));
        }

        public Task<AtomicCouponRedeemSqlRow?> ExecuteConditionalRedeemCouponAsync(string sql, Guid couponId, DateTimeOffset updatedAt, CancellationToken cancellationToken)
        {
            Operations.Add("redeem_coupon");
            return Task.FromResult(ConditionalRedeemHandler?.Invoke(sql, couponId, updatedAt));
        }

        public Task<CouponDiagnosticSqlRow?> QueryCouponDiagnosticAsync(string sql, Guid couponId, Guid buyerId, CancellationToken cancellationToken)
        {
            Operations.Add("diag_coupon");
            return Task.FromResult(CouponDiagnosticHandler?.Invoke(sql, couponId, buyerId));
        }

        public Task<int> ExecuteConditionalRevertUserUsageAsync(string sql, Guid couponId, Guid buyerId, DateTimeOffset updatedAt, CancellationToken cancellationToken)
        {
            Operations.Add("revert_user_usage");
            return Task.FromResult(1);
        }

        public Task<int> ExecuteConditionalRevertCouponAsync(string sql, Guid couponId, DateTimeOffset updatedAt, CancellationToken cancellationToken)
        {
            Operations.Add("revert_coupon");
            return Task.FromResult(1);
        }

        public Task<AtomicPromotionBudgetSqlRow?> ExecuteConditionalReservePromotionBudgetAsync(string sql, Guid promotionId, long amountMinorUnits, string currencyCode, DateTimeOffset updatedAt, CancellationToken cancellationToken)
        {
            Operations.Add("reserve_promo_budget");
            return Task.FromResult(ReservePromotionBudgetHandler?.Invoke(sql, promotionId, amountMinorUnits, currencyCode, updatedAt));
        }

        public Task<PromotionBudgetDiagnosticSqlRow?> QueryPromotionBudgetDiagnosticAsync(string sql, Guid promotionId, CancellationToken cancellationToken)
        {
            Operations.Add("diag_promo_budget");
            return Task.FromResult(PromotionDiagnosticHandler?.Invoke(sql, promotionId));
        }

        public Task<int> ExecuteConditionalRevertPromotionBudgetAsync(string sql, Guid promotionId, long amountMinorUnits, string currencyCode, DateTimeOffset updatedAt, CancellationToken cancellationToken)
        {
            Operations.Add("revert_promo_budget");
            return Task.FromResult(1);
        }
    }

    private sealed class InMemoryCouponRepository : ICouponRepository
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

    private sealed class InMemoryPromotionRepository : IPromotionRepository
    {
        private readonly List<Promotion> _promotions = [];
        private readonly List<PromotionBudgetUsage> _usages = [];

        public IReadOnlyList<PromotionBudgetUsage> BudgetUsages => _usages;

        public Task<Promotion?> GetByIdAsync(PromotionId promotionId, CancellationToken cancellationToken) =>
            Task.FromResult(_promotions.FirstOrDefault(p => p.Id == promotionId));

        public Task<IReadOnlyList<Promotion>> GetActiveByStoreIdsAsync(
            IReadOnlyCollection<Guid> storeIds,
            DateTimeOffset asOfUtc,
            CancellationToken cancellationToken)
        {
            HashSet<Guid> lookup = [.. storeIds];
            IReadOnlyList<Promotion> active =
            [
                .. _promotions.Where(p =>
                    lookup.Contains(p.StoreId)
                    && p.IsActive
                    && !p.ExpiredAt.HasValue
                    && p.IsEffectiveAt(asOfUtc)),
            ];
            return Task.FromResult(active);
        }

        public void Add(Promotion promotion) => _promotions.Add(promotion);

        public Task<IReadOnlyList<PromotionBudgetUsage>> GetActiveBudgetUsagesByOrderGroupAsync(Guid orderGroupId, Guid? storeId, CancellationToken cancellationToken)
        {
            IReadOnlyList<PromotionBudgetUsage> matches =
            [
                .. _usages.Where(u =>
                    u.OrderGroupId == orderGroupId
                    && u.Status == PromotionBudgetUsageStatus.Reserved
                    && (!storeId.HasValue || u.StoreId == storeId.Value)),
            ];
            return Task.FromResult(matches);
        }

        public Task<bool> HasBudgetUsageForOrderGroupAsync(Guid orderGroupId, IReadOnlyCollection<PromotionId> promotionIds, CancellationToken cancellationToken)
        {
            HashSet<PromotionId> ids = [.. promotionIds];
            return Task.FromResult(_usages.Any(u => u.OrderGroupId == orderGroupId && ids.Contains(u.PromotionId)));
        }

        public void AddBudgetUsage(PromotionBudgetUsage usage) => _usages.Add(usage);

        public Task<IReadOnlyList<Promotion>> GetExpiredActiveAsync(DateTimeOffset asOfUtc, int batchSize, CancellationToken cancellationToken)
        {
            throw new NotImplementedException();
        }

        public Task<PlatformCampaign?> GetPlatformCampaignByIdAsync(PlatformCampaignId campaignId, CancellationToken cancellationToken)
        {
            throw new NotImplementedException();
        }

        public void AddPlatformCampaign(PlatformCampaign campaign)
        {
            throw new NotImplementedException();
        }

        public Task<bool> HasStoreOptInForCampaignAsync(PlatformCampaignId campaignId, Guid storeId, CancellationToken cancellationToken)
        {
            throw new NotImplementedException();
        }
    }

    private sealed class StubAtomicCouponCounter : IAtomicCouponCounter
    {
        public int RedeemCalls { get; private set; }

        public int RevertCouponCalls { get; private set; }

        public int RevertPromotionBudgetCalls { get; private set; }

        public AtomicCouponRedeemResult? NextRedeemResult { get; set; }

        public AtomicPromotionBudgetReserveResult? NextReservePromotionResult { get; set; }

        public Task<AtomicCouponRedeemResult> TryRedeemCouponAsync(CouponId couponId, Guid buyerId, CancellationToken cancellationToken)
        {
            RedeemCalls++;
            return Task.FromResult(NextRedeemResult ?? AtomicCouponRedeemResult.Failure(CouponErrors.Exhausted));
        }

        public Task<Result> TryRevertCouponAsync(CouponId couponId, Guid buyerId, CancellationToken cancellationToken)
        {
            RevertCouponCalls++;
            return Task.FromResult(Result.Success());
        }

        public Task<AtomicPromotionBudgetReserveResult> TryReservePromotionBudgetsAsync(IReadOnlyCollection<AtomicPromotionBudgetRequest> lines, CancellationToken cancellationToken) =>
            Task.FromResult(NextReservePromotionResult ?? AtomicPromotionBudgetReserveResult.Failure(lines.First().PromotionId, PromotionErrors.BudgetExhausted));

        public Task<Result> TryRevertPromotionBudgetsAsync(IReadOnlyCollection<AtomicPromotionBudgetRequest> lines, CancellationToken cancellationToken)
        {
            RevertPromotionBudgetCalls++;
            return Task.FromResult(Result.Success());
        }
    }
}
