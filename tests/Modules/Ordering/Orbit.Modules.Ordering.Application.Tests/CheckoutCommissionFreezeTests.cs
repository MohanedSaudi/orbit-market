using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Ordering.Application.Checkout;
using Orbit.Modules.Ordering.Application.Checkout.StartCheckout;
using Orbit.Modules.Ordering.Application.IntegrationEventHandlers;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Ordering.Application.Tests;

public sealed class CheckoutCommissionFreezeTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 14, 15, 0, 0, TimeSpan.Zero);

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
    public async Task StartCheckoutAndOrderPlacement_Freezes10PercentForFashionSilverProAndFloor3Percent_AndLaterTierChangesNeverAlterExistingOrders()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FixedTimeProvider clock = new(BaseTime);

        Guid buyerId = Guid.CreateVersion7(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid fashionCategoryId = Guid.CreateVersion7(BaseTime);
        Guid groceriesCategoryId = Guid.CreateVersion7(BaseTime);
        Guid fashionSkuId = Guid.CreateVersion7(BaseTime);
        Guid groceriesSkuId = Guid.CreateVersion7(BaseTime);

        InMemoryCartRepo carts = new();
        InMemoryOrderGroupRepo orderGroups = new();
        InMemorySubOrderRepo subOrders = new();
        DynamicCommissionPaymentsGateway paymentsGateway = new();

        // Simulate Payments state before order 1: Fashion 12%, Groceries 5%, Silver (1%) + Pro (1%)
        paymentsGateway.CategoryBaseRates[fashionCategoryId] = (0.12m, 500L);
        paymentsGateway.CategoryBaseRates[groceriesCategoryId] = (0.05m, 0L);
        paymentsGateway.TierReductionRate = 0.01m; // Silver
        paymentsGateway.PlanReductionRate = 0.01m; // Pro

        Cart cart1 = Cart.CreateForBuyer(buyerId, clock).Value;
        Assert.True(cart1.AddItem(fashionSkuId, storeId, Quantity.CreatePositive(1).Value, clock).IsSuccess);
        Assert.True(cart1.AddItem(groceriesSkuId, storeId, Quantity.CreatePositive(1).Value, clock).IsSuccess);
        carts.ActiveCart = cart1;

        StartCheckoutCommandHandler checkoutHandler = new(
            carts,
            orderGroups,
            new VerifiedIdentityGateway(),
            new CategoryPricingGateway(storeId, fashionSkuId, fashionCategoryId, groceriesSkuId, groceriesCategoryId, BaseTime),
            new StubInventoryGateway(BaseTime),
            paymentsGateway,
            clock,
            NullLogger<StartCheckoutCommandHandler>.Instance);

        Result<StartCheckoutResponse> checkout1 = await checkoutHandler.HandleAsync(
            new StartCheckoutCommand(buyerId, true, "idem-commission-order-1", "Card", ValidAddress),
            ct);

        Assert.True(checkout1.IsSuccess);
        OrderGroup group1 = Assert.Single(orderGroups.Items);
        Assert.NotNull(group1.PricingSnapshot);
        Assert.Equal(0.10m, group1.PricingSnapshot.Lines.Single(l => l.SkuId == fashionSkuId).CommissionRate);
        Assert.Equal(500L, group1.PricingSnapshot.Lines.Single(l => l.SkuId == fashionSkuId).MinItemCommissionFeeMinorUnits);
        Assert.Equal(0.03m, group1.PricingSnapshot.Lines.Single(l => l.SkuId == groceriesSkuId).CommissionRate);

        OnPaymentAuthorizedHandler authHandler = new(
            orderGroups,
            subOrders,
            new CheckoutSagaCompensation(
                new StubInventoryGateway(BaseTime),
                paymentsGateway,
                clock,
                NullLogger<CheckoutSagaCompensation>.Instance),
            clock,
            NullLogger<OnPaymentAuthorizedHandler>.Instance);

        await authHandler.HandleAsync(
            CreateAuthContext(group1.Id.Value, checkout1.Value.PaymentIntentId, buyerId),
            ct);

        SubOrder placedOrder1 = Assert.Single(subOrders.Items);
        OrderLine fashionLine1 = placedOrder1.Lines.Single(l => l.SkuId == fashionSkuId);
        OrderLine groceriesLine1 = placedOrder1.Lines.Single(l => l.SkuId == groceriesSkuId);
        Assert.Equal(0.10m, fashionLine1.PriceSnapshot.CommissionRate);
        Assert.Equal(500L, fashionLine1.PriceSnapshot.MinItemCommissionFeeMinorUnits);
        Assert.Equal(0.03m, groceriesLine1.PriceSnapshot.CommissionRate);

        // Vendor later upgrades to Gold (2% reduction): Fashion becomes 9% (12 - 2 - 1), Groceries stays floored at 3% (max(3%, 5 - 2 - 1))
        paymentsGateway.TierReductionRate = 0.02m;

        Cart cart2 = Cart.CreateForBuyer(buyerId, clock).Value;
        Assert.True(cart2.AddItem(fashionSkuId, storeId, Quantity.CreatePositive(1).Value, clock).IsSuccess);
        Assert.True(cart2.AddItem(groceriesSkuId, storeId, Quantity.CreatePositive(1).Value, clock).IsSuccess);
        carts.ActiveCart = cart2;

        Result<StartCheckoutResponse> checkout2 = await checkoutHandler.HandleAsync(
            new StartCheckoutCommand(buyerId, true, "idem-commission-order-2", "Card", ValidAddress),
            ct);
        Assert.True(checkout2.IsSuccess);
        OrderGroup group2 = orderGroups.Items.Single(g => g.Id.Value == checkout2.Value.OrderGroupId);

        await authHandler.HandleAsync(
            CreateAuthContext(group2.Id.Value, checkout2.Value.PaymentIntentId, buyerId),
            ct);

        SubOrder placedOrder2 = subOrders.Items.Single(s => s.OrderGroupId == group2.Id);
        Assert.Equal(0.09m, placedOrder2.Lines.Single(l => l.SkuId == fashionSkuId).PriceSnapshot.CommissionRate);
        Assert.Equal(0.03m, placedOrder2.Lines.Single(l => l.SkuId == groceriesSkuId).PriceSnapshot.CommissionRate);

        // Existing order 1 retains its original frozen 10% Fashion rate
        Assert.Equal(0.10m, placedOrder1.Lines.Single(l => l.SkuId == fashionSkuId).PriceSnapshot.CommissionRate);
    }

    private static ConsumeContext<PaymentAuthorizedIntegrationEvent> CreateAuthContext(
        Guid orderGroupId,
        Guid paymentIntentId,
        Guid buyerId) =>
        new(
            Message: new PaymentAuthorizedIntegrationEvent(
                Guid.CreateVersion7(),
                BaseTime,
                paymentIntentId,
                orderGroupId,
                buyerId,
                75_000,
                "EGP",
                "Paymob",
                "tx-1"),
            EventId: Guid.CreateVersion7(),
            EventType: PaymentsEventTypes.PaymentAuthorized,
            Version: 1,
            OccurredAt: BaseTime,
            AggregateId: paymentIntentId.ToString("D"),
            AggregateVersion: 1,
            CorrelationId: Guid.CreateVersion7().ToString("N"),
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class InMemoryCartRepo : ICartRepository
    {
        public Cart? ActiveCart { get; set; }

        public Task<Cart?> GetByIdAsync(CartId cartId, CancellationToken cancellationToken) =>
            Task.FromResult(ActiveCart?.Id == cartId ? ActiveCart : null);

        public Task<Cart?> GetActiveByBuyerIdAsync(Guid buyerId, CancellationToken cancellationToken) =>
            Task.FromResult(ActiveCart?.BuyerId == buyerId ? ActiveCart : null);

        public Task<Cart?> GetActiveByGuestTokenAsync(string guestToken, CancellationToken cancellationToken) =>
            Task.FromResult<Cart?>(null);

        public Task AddAsync(Cart cart, CancellationToken cancellationToken)
        {
            ActiveCart = cart;
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryOrderGroupRepo : IOrderGroupRepository
    {
        public List<OrderGroup> Items { get; } = [];

        public Task<OrderGroup?> GetByIdAsync(OrderGroupId orderGroupId, CancellationToken cancellationToken) =>
            Task.FromResult(Items.SingleOrDefault(x => x.Id == orderGroupId));

        public Task<OrderGroup?> GetByIdempotencyKeyAsync(Guid buyerId, string idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(Items.SingleOrDefault(x => x.BuyerId == buyerId && x.IdempotencyKey == idempotencyKey));

        public Task<OrderGroup?> GetByPaymentIntentIdAsync(Guid paymentIntentId, CancellationToken cancellationToken) =>
            Task.FromResult(Items.SingleOrDefault(x => x.PaymentIntentId == paymentIntentId));

        public Task<OrderGroup?> GetByReservationIdAsync(Guid reservationId, CancellationToken cancellationToken) =>
            Task.FromResult(Items.SingleOrDefault(x => x.ReservationIds.Contains(reservationId)));

        public Task AddAsync(OrderGroup orderGroup, CancellationToken cancellationToken)
        {
            Items.Add(orderGroup);
            return Task.CompletedTask;
        }

        public Task<OrderGroup?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken)
        {
            throw new NotImplementedException();
        }

        public Task<IReadOnlyList<OrderGroup>> GetByBuyerIdAsync(Guid buyerId, CancellationToken cancellationToken)
        {
            throw new NotImplementedException();
        }
    }

    private sealed class InMemorySubOrderRepo : ISubOrderRepository
    {
        public List<SubOrder> Items { get; } = [];

        public Task<SubOrder?> GetByIdAsync(SubOrderId subOrderId, CancellationToken cancellationToken) =>
            Task.FromResult(Items.SingleOrDefault(x => x.Id == subOrderId));

        public Task<IReadOnlyList<SubOrder>> GetByOrderGroupIdAsync(OrderGroupId orderGroupId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SubOrder>>([.. Items.Where(x => x.OrderGroupId == orderGroupId)]);

        public Task<IReadOnlyList<SubOrder>> GetByBuyerIdAsync(Guid buyerId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SubOrder>>([.. Items.Where(x => x.BuyerId == buyerId)]);

        public Task<IReadOnlyList<SubOrder>> GetUnshippedByStoreIdAsync(Guid storeId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SubOrder>>([.. Items.Where(x => x.StoreId == storeId)]);

        public Task AddRangeAsync(IEnumerable<SubOrder> subOrders, CancellationToken cancellationToken)
        {
            Items.AddRange(subOrders);
            return Task.CompletedTask;
        }
    }

    private sealed class VerifiedIdentityGateway : IIdentityCheckoutGateway
    {
        public Task<Result<bool>> IsEmailVerifiedAsync(Guid buyerId, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(true));
    }

    private sealed class CategoryPricingGateway(
        Guid storeId,
        Guid fashionSkuId,
        Guid fashionCategoryId,
        Guid groceriesSkuId,
        Guid groceriesCategoryId,
        DateTimeOffset now) : IPricingCheckoutGateway
    {
        public Task<Result<PriceCartResultDto>> PriceCartAsync(
            PriceCartRequestDto request,
            CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new PriceCartResultDto(
                Succeeded: true,
                Snapshot: new PriceSnapshotDto(
                    Guid.CreateVersion7(),
                    now,
                    "EGP",
                    [
                        new PriceSnapshotLineDto(fashionSkuId, storeId, "FASH-1", 1, 50_000, 50_000, 0, 50_000, 0.14m, 6_140, 0.10m, "EGP", fashionCategoryId),
                        new PriceSnapshotLineDto(groceriesSkuId, storeId, "GROC-1", 1, 20_000, 20_000, 0, 20_000, 0.14m, 2_456, 0.10m, "EGP", groceriesCategoryId),
                    ],
                    [new VendorShippingBreakdownDto(storeId, 5_000, "EGP")],
                    TotalGrossMinorUnits: 70_000,
                    TotalDiscountMinorUnits: 0,
                    TotalNetMinorUnits: 70_000,
                    TotalTaxMinorUnits: 8_596,
                    TotalShippingMinorUnits: 5_000,
                    GrandTotalMinorUnits: 75_000),
                ErrorCode: null,
                ErrorDescription: null,
                FailedSkuId: null)));

        public Task<Result<RedeemCouponResultDto>> RedeemCouponAsync(RedeemCouponRequestDto request, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new RedeemCouponResultDto(true, Guid.CreateVersion7(), 1, null, false, null, null)));

        public Task<Result<RevertCouponRedemptionResultDto>> RevertCouponRedemptionAsync(RevertCouponRedemptionRequestDto request, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new RevertCouponRedemptionResultDto(1, 0)));

        public Task<Result<ReservePromotionBudgetsResultDto>> ReservePromotionBudgetsAsync(ReservePromotionBudgetsRequestDto request, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new ReservePromotionBudgetsResultDto(true, [], null, null, null)));

        public Task<Result<ReleasePromotionBudgetsResultDto>> ReleasePromotionBudgetsAsync(ReleasePromotionBudgetsRequestDto request, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new ReleasePromotionBudgetsResultDto(0)));
    }

    private sealed class StubInventoryGateway(DateTimeOffset now) : IInventoryCheckoutGateway
    {
        public Task<Result<ReserveStockResultDto>> ReserveStockAsync(
            ReserveStockRequestDto request,
            CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new ReserveStockResultDto(
                Succeeded: true,
                ReservationId: Guid.CreateVersion7(),
                ExpiresAt: now.AddMinutes(10),
                ErrorCode: null,
                ErrorDescription: null,
                FailedSkuId: null)));

        public Task<Result<ReservationOperationResultDto>> ReleaseReservationAsync(
            Guid reservationId,
            string reason,
            CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new ReservationOperationResultDto(true, null, null)));
    }

    private sealed class DynamicCommissionPaymentsGateway : IPaymentsCheckoutGateway
    {
        private const decimal GlobalFloorRate = 0.03m;

        public Dictionary<Guid, (decimal BaseRate, long MinItemFeeMinorUnits)> CategoryBaseRates { get; } = [];

        public decimal TierReductionRate { get; set; }

        public decimal PlanReductionRate { get; set; }

        public Task<Result<InitiatePaymentResultDto>> InitiatePaymentAsync(
            InitiatePaymentRequestDto request,
            CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new InitiatePaymentResultDto(
                Succeeded: true,
                PaymentIntentId: Guid.CreateVersion7(),
                CaptureMode: "AuthThenCapture",
                ClientToken: "tok",
                RedirectUrl: null,
                ErrorCode: null,
                ErrorDescription: null)));

        public Task<Result<PaymentOperationResultDto>> VoidAuthorizationAsync(
            VoidAuthorizationRequestDto request,
            CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new PaymentOperationResultDto(true, request.PaymentIntentId, "Voided", 0, 0, null, null)));

        public Task<Result<IReadOnlyList<ResolvedCommissionRateDto>>?> ResolveCommissionRatesAsync(
            IReadOnlyList<ResolveCommissionRateRequestDto> requests,
            CancellationToken cancellationToken)
        {
            List<ResolvedCommissionRateDto> resolved = [];
            foreach (ResolveCommissionRateRequestDto req in requests)
            {
                (decimal baseRate, long minFee) = CategoryBaseRates.TryGetValue(req.CategoryId, out (decimal BaseRate, long MinItemFeeMinorUnits) cfg)
                    ? cfg
                    : (0.10m, 0L);
                decimal effective = Math.Max(GlobalFloorRate, baseRate - TierReductionRate - PlanReductionRate);
                resolved.Add(new ResolvedCommissionRateDto(
                    req.VendorId,
                    req.CategoryId,
                    effective,
                    baseRate,
                    TierReductionRate,
                    PlanReductionRate,
                    GlobalFloorRate,
                    minFee,
                    "EGP"));
            }

            return Task.FromResult<Result<IReadOnlyList<ResolvedCommissionRateDto>>?>(
                Result.Success<IReadOnlyList<ResolvedCommissionRateDto>>(resolved));
        }
    }
}
