using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Ordering.Application.Carts.ExpireCarts;
using Orbit.Modules.Ordering.Application.Carts.GetCart;
using Orbit.Modules.Ordering.Application.Checkout;
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Application.Orders.ListBuyerOrders;
using Orbit.Modules.Ordering.Application.Orders.ListVendorPickList;
using Orbit.Modules.Ordering.Application.Returns;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Domain.Returns;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Pricing.Contracts;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Ordering.Application.Tests;

internal sealed class FakeTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
{
    private DateTimeOffset _utcNow = initialUtcNow.ToUniversalTime();

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
}

internal sealed class FakeCartRepository : ICartRepository
{
    public List<Cart> Carts { get; } = [];

    public Task<Cart?> GetByIdAsync(CartId cartId, CancellationToken cancellationToken) =>
        Task.FromResult(Carts.FirstOrDefault(c => c.Id == cartId));

    public Task<Cart?> GetActiveByBuyerIdAsync(Guid buyerId, CancellationToken cancellationToken) =>
        Task.FromResult(Carts.FirstOrDefault(c => c.BuyerId == buyerId && c.Status == CartStatus.Active));

    public Task<Cart?> GetActiveByGuestTokenAsync(string guestToken, CancellationToken cancellationToken) =>
        Task.FromResult(Carts.FirstOrDefault(c =>
            string.Equals(c.GuestToken, guestToken, StringComparison.Ordinal) &&
            c.Status == CartStatus.Active));

    public Task AddAsync(Cart cart, CancellationToken cancellationToken)
    {
        Carts.Add(cart);
        return Task.CompletedTask;
    }
}

internal sealed class FakeCartReadRepository(FakeCartRepository writeRepo) : ICartReadRepository
{
    public Task<CartDto?> GetActiveByBuyerIdAsync(
        Guid buyerId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        Cart? cart = writeRepo.Carts.FirstOrDefault(c =>
            c.BuyerId == buyerId &&
            c.Status == CartStatus.Active &&
            c.ExpiresAt > nowUtc);
        return Task.FromResult(cart is null ? null : ToDto(cart));
    }

    public Task<CartDto?> GetActiveByGuestTokenAsync(
        string guestToken,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        Cart? cart = writeRepo.Carts.FirstOrDefault(c =>
            string.Equals(c.GuestToken, guestToken, StringComparison.Ordinal) &&
            c.Status == CartStatus.Active &&
            c.ExpiresAt > nowUtc);
        return Task.FromResult(cart is null ? null : ToDto(cart));
    }

    private static CartDto ToDto(Cart cart) =>
        new(
            cart.Id.Value,
            cart.BuyerId,
            cart.GuestToken,
            cart.Status.ToString(),
            cart.ExpiresAt,
            [.. cart.Items.Select(i => new CartItemDto(i.Id.Value, i.SkuId, i.StoreId, i.Quantity.Value))]);
}

internal sealed class FakeExpiredCartBatchClaimer(FakeCartRepository writeRepo) : IExpiredCartBatchClaimer
{
    public Task<IReadOnlyList<Cart>> ClaimExpiredBatchAsync(
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Cart> expired =
        [
            .. writeRepo.Carts
                .Where(c => c.Status == CartStatus.Active && c.ExpiresAt <= asOfUtc)
                .OrderBy(c => c.ExpiresAt)
                .Take(batchSize),
        ];

        return Task.FromResult(expired);
    }
}

internal sealed class FakePricingApi : IPricingApi
{
    public Dictionary<Guid, SkuPriceDto> PricesBySku { get; } = [];

    public int GetSkuPricesCallCount { get; private set; }

    public void SetPrice(
        Guid skuId,
        Guid storeId,
        long unitPriceMinorUnits,
        string currencyCode = "EGP",
        decimal taxRate = 0.14m,
        string? skuCode = null,
        DateTimeOffset? updatedAt = null)
    {
        PricesBySku[skuId] = new SkuPriceDto(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            storeId,
            skuId,
            skuCode ?? $"SKU-{skuId:N}"[..12],
            unitPriceMinorUnits,
            currencyCode,
            taxRate,
            IsPriced: true,
            updatedAt ?? DateTimeOffset.UnixEpoch);
    }

    public Task<PriceCartResultDto> PriceCartAsync(PriceCartRequestDto request, CancellationToken cancellationToken) =>
        Task.FromResult(new PriceCartResultDto(false, null, "NotUsed", "Not configured in fake.", null));

    public Task<SkuPriceDto?> GetSkuPriceAsync(Guid skuId, CancellationToken cancellationToken) =>
        Task.FromResult(PricesBySku.GetValueOrDefault(skuId));

    public Task<IReadOnlyList<SkuPriceDto>> GetSkuPricesAsync(
        IReadOnlyCollection<Guid> skuIds,
        CancellationToken cancellationToken)
    {
        GetSkuPricesCallCount++;
        IReadOnlyList<SkuPriceDto> list =
        [
            .. skuIds
                .Distinct()
                .Where(PricesBySku.ContainsKey)
                .Select(id => PricesBySku[id]),
        ];
        return Task.FromResult(list);
    }
}

internal sealed class FakeOrderGroupRepository : IOrderGroupRepository
{
    public List<OrderGroup> Items { get; } = [];

    public Task<OrderGroup?> GetByIdAsync(OrderGroupId orderGroupId, CancellationToken cancellationToken) =>
        Task.FromResult(Items.FirstOrDefault(x => x.Id == orderGroupId));

    public Task<OrderGroup?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
        Task.FromResult(Items.FirstOrDefault(x => string.Equals(x.IdempotencyKey, idempotencyKey, StringComparison.Ordinal)));

    public Task<IReadOnlyList<OrderGroup>> GetByBuyerIdAsync(Guid buyerId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<OrderGroup>>([.. Items.Where(x => x.BuyerId == buyerId)]);

    public Task AddAsync(OrderGroup orderGroup, CancellationToken cancellationToken)
    {
        Items.Add(orderGroup);
        return Task.CompletedTask;
    }
}

internal sealed class FakeSubOrderRepository : ISubOrderRepository
{
    public List<SubOrder> Items { get; } = [];

    public Task<SubOrder?> GetByIdAsync(SubOrderId subOrderId, CancellationToken cancellationToken) =>
        Task.FromResult(Items.FirstOrDefault(x => x.Id == subOrderId));

    public Task<IReadOnlyList<SubOrder>> GetByOrderGroupIdAsync(OrderGroupId orderGroupId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<SubOrder>>([.. Items.Where(x => x.OrderGroupId == orderGroupId)]);

    public Task<IReadOnlyList<SubOrder>> GetByBuyerIdAsync(Guid buyerId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<SubOrder>>([.. Items.Where(x => x.BuyerId == buyerId)]);

    public Task<IReadOnlyList<SubOrder>> GetUnshippedByStoreIdAsync(Guid storeId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<SubOrder>>([
            .. Items.Where(x => x.StoreId == storeId && x.IsUnshippedOpenOrder()),
        ]);

    public Task AddRangeAsync(IEnumerable<SubOrder> subOrders, CancellationToken cancellationToken)
    {
        Items.AddRange(subOrders);
        return Task.CompletedTask;
    }
}

internal sealed class FakeIdentityCheckoutGateway : IIdentityCheckoutGateway
{
    public bool IsVerified { get; set; } = true;

    public int CallCount { get; private set; }

    public Task<Result<bool>> IsEmailVerifiedAsync(Guid buyerId, CancellationToken cancellationToken)
    {
        CallCount++;
        return Task.FromResult(Result.Success(IsVerified));
    }
}

internal sealed class FakePricingCheckoutGateway(List<string> callSequence, TimeProvider clock) : IPricingCheckoutGateway
{
    public Dictionary<Guid, (Guid StoreId, string SkuCode, long UnitPriceMinorUnits)> StoreBySku { get; } = [];

    public Error? Failure { get; set; }

    public Task<Result<PriceCartResultDto>> PriceCartAsync(PriceCartRequestDto request, CancellationToken cancellationToken)
    {
        callSequence.Add("PriceCart");
        if (Failure is not null)
        {
            return Task.FromResult(Result.Failure<PriceCartResultDto>(Failure));
        }

        List<PriceSnapshotLineDto> lines = [];
        foreach (PriceCartLineRequestDto line in request.Lines)
        {
            (Guid storeId, string skuCode, long unitPrice) = StoreBySku[line.SkuId];
            long gross = unitPrice * line.Quantity;
            long tax = (long)Math.Round(gross * 0.14m / 1.14m, MidpointRounding.AwayFromZero);
            lines.Add(new PriceSnapshotLineDto(
                line.SkuId,
                storeId,
                skuCode,
                line.Quantity,
                unitPrice,
                gross,
                0,
                gross,
                0.14m,
                tax,
                0.10m,
                "EGP"));
        }

        List<VendorShippingBreakdownDto> shippings =
        [
            .. lines.Select(l => l.StoreId).Distinct().Select(storeId => new VendorShippingBreakdownDto(storeId, 5_000, "EGP")),
        ];

        long totalNet = lines.Sum(l => l.NetAmountMinorUnits);
        long totalTax = lines.Sum(l => l.TaxAmountMinorUnits);
        long totalShipping = shippings.Sum(s => s.ShippingAmountMinorUnits);

        var snapshot = new PriceSnapshotDto(
            Guid.CreateVersion7(),
            clock.GetUtcNow(),
            "EGP",
            lines,
            shippings,
            totalNet,
            0,
            totalNet,
            totalTax,
            totalShipping,
            totalNet + totalShipping);

        return Task.FromResult(Result.Success(new PriceCartResultDto(true, snapshot, null, null, null)));
    }

    public Task<Result<RedeemCouponResultDto>> RedeemCouponAsync(RedeemCouponRequestDto request, CancellationToken cancellationToken)
    {
        callSequence.Add("RedeemCoupon");
        return Task.FromResult(Result.Success(new RedeemCouponResultDto(true, Guid.CreateVersion7(), 1, null, false, null, null)));
    }

    public Task<Result<RevertCouponRedemptionResultDto>> RevertCouponRedemptionAsync(RevertCouponRedemptionRequestDto request, CancellationToken cancellationToken)
    {
        callSequence.Add("RevertCouponRedemption");
        return Task.FromResult(Result.Success(new RevertCouponRedemptionResultDto(1, 0)));
    }

    public Task<Result<ReservePromotionBudgetsResultDto>> ReservePromotionBudgetsAsync(ReservePromotionBudgetsRequestDto request, CancellationToken cancellationToken)
    {
        callSequence.Add("ReservePromotionBudgets");
        return Task.FromResult(Result.Success(new ReservePromotionBudgetsResultDto(true, [.. request.Lines.Select(_ => Guid.CreateVersion7())], null, null, null)));
    }

    public Task<Result<ReleasePromotionBudgetsResultDto>> ReleasePromotionBudgetsAsync(ReleasePromotionBudgetsRequestDto request, CancellationToken cancellationToken)
    {
        callSequence.Add("ReleasePromotionBudgets");
        return Task.FromResult(Result.Success(new ReleasePromotionBudgetsResultDto(1)));
    }
}

internal sealed class FakeInventoryCheckoutGateway(List<string> callSequence, TimeProvider clock) : IInventoryCheckoutGateway
{
    public Error? ReserveFailure { get; set; }

    public ReservationOperationResultDto? ReleaseResultOverride { get; set; }

    public Guid LastReservedId { get; private set; }

    public List<Guid> ReleasedReservationIds { get; } = [];

    public Task<Result<ReserveStockResultDto>> ReserveStockAsync(ReserveStockRequestDto request, CancellationToken cancellationToken)
    {
        callSequence.Add("ReserveStock");
        if (ReserveFailure is not null)
        {
            return Task.FromResult(Result.Failure<ReserveStockResultDto>(ReserveFailure));
        }

        LastReservedId = Guid.CreateVersion7();
        return Task.FromResult(Result.Success(new ReserveStockResultDto(
            true,
            LastReservedId,
            clock.GetUtcNow().AddMinutes(10),
            null,
            null,
            null)));
    }

    public Task<Result<ReservationOperationResultDto>> ReleaseReservationAsync(
        Guid reservationId,
        string reason,
        CancellationToken cancellationToken)
    {
        callSequence.Add("ReleaseReservation");
        ReleasedReservationIds.Add(reservationId);
        return Task.FromResult(Result.Success(ReleaseResultOverride ?? new ReservationOperationResultDto(true, null, null)));
    }
}

internal sealed class FakePaymentsCheckoutGateway(List<string> callSequence) : IPaymentsCheckoutGateway
{
    public Error? InitiateFailure { get; set; }

    public PaymentOperationResultDto? VoidResultOverride { get; set; }

    public List<Guid> VoidedPaymentIntentIds { get; } = [];

    public List<string> VoidReasons { get; } = [];

    public Task<Result<InitiatePaymentResultDto>> InitiatePaymentAsync(InitiatePaymentRequestDto request, CancellationToken cancellationToken)
    {
        callSequence.Add("InitiatePayment");
        if (InitiateFailure is not null)
        {
            return Task.FromResult(Result.Failure<InitiatePaymentResultDto>(InitiateFailure));
        }

        return Task.FromResult(Result.Success(new InitiatePaymentResultDto(
            true,
            Guid.CreateVersion7(),
            "AuthThenCapture",
            "3ds-client-token",
            "https://paymob.test/3ds",
            null,
            null)));
    }

    public Task<Result<PaymentOperationResultDto>> VoidAuthorizationAsync(VoidAuthorizationRequestDto request, CancellationToken cancellationToken)
    {
        callSequence.Add("VoidAuthorization");
        VoidedPaymentIntentIds.Add(request.PaymentIntentId);
        VoidReasons.Add(request.Reason);
        return Task.FromResult(Result.Success(VoidResultOverride ?? new PaymentOperationResultDto(
            true,
            request.PaymentIntentId,
            "Voided",
            0,
            0,
            null,
            null)));
    }
}

internal sealed class FakeVendorsStoreGateway : IVendorsStoreGateway
{
    private readonly HashSet<(Guid StoreId, Guid UserId)> _members = [];

    public Error? Failure { get; set; }

    public void AddMember(Guid storeId, Guid userId) => _members.Add((storeId, userId));

    public Task<Result<bool>> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken) =>
        Failure is not null
            ? Task.FromResult(Result.Failure<bool>(Failure))
            : Task.FromResult(Result.Success(_members.Contains((storeId, userId))));
}

internal sealed class FakeOrderReadRepository(FakeSubOrderRepository subOrders) : IOrderReadRepository
{
    public Task<IReadOnlyList<VendorPickListLine>> ListVendorPickListAsync(
        Guid storeId,
        int limit,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<VendorPickListLine> lines =
        [
            .. subOrders.Items
                .Where(so => so.StoreId == storeId && so.Status == SubOrderStatus.Confirmed)
                .OrderBy(so => so.ConfirmedAt ?? so.PlacedAt)
                .ThenBy(so => so.PlacedAt)
                .ThenBy(so => so.Id.Value)
                .SelectMany(so => so.Lines
                    .Where(l => !l.IsCancelled)
                    .OrderBy(l => l.Id.Value)
                    .Select(l => new VendorPickListLine(
                        so.Id.Value,
                        so.OrderGroupId.Value,
                        l.Id.Value,
                        l.SkuId,
                        l.SkuCode,
                        l.Quantity.Value,
                        so.PlacedAt,
                        so.ConfirmedAt ?? so.PlacedAt)))
                .Take(limit),
        ];
        return Task.FromResult(lines);
    }

    public Task<IReadOnlyList<BuyerOrderSummary>> ListBuyerOrdersAsync(
        Guid buyerId,
        string? statusFilter,
        int limit,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<BuyerOrderSummary> orders =
        [
            .. subOrders.Items
                .Where(so => so.BuyerId == buyerId &&
                    (statusFilter is null || string.Equals(so.Status.ToString(), statusFilter, StringComparison.Ordinal)))
                .OrderByDescending(so => so.PlacedAt)
                .ThenByDescending(so => so.Id.Value)
                .Take(limit)
                .Select(so => new BuyerOrderSummary(
                    so.Id.Value,
                    so.OrderGroupId.Value,
                    so.StoreId,
                    so.Status.ToString(),
                    so.Subtotal.MinorUnits,
                    so.ShippingFee.MinorUnits,
                    so.Total.MinorUnits,
                    so.Currency.Code,
                    so.Lines.Count(l => !l.IsCancelled),
                    so.Lines.Where(l => !l.IsCancelled).Sum(l => l.Quantity.Value),
                    so.PlacedAt,
                    so.ConfirmedAt,
                    so.PackedAt,
                    so.ShippedAt,
                    so.DeliveredAt,
                    so.CancelledAt)),
        ];
        return Task.FromResult(orders);
    }

    public Task<OrderTimelineRecord?> GetOrderTimelineRecordAsync(
        Guid subOrderId,
        CancellationToken cancellationToken)
    {
        SubOrder? so = subOrders.Items.FirstOrDefault(x => x.Id.Value == subOrderId);
        if (so is null)
        {
            return Task.FromResult<OrderTimelineRecord?>(null);
        }

        return Task.FromResult<OrderTimelineRecord?>(new OrderTimelineRecord(
            so.Id.Value,
            so.OrderGroupId.Value,
            so.BuyerId,
            so.StoreId,
            so.Status.ToString(),
            so.PlacedAt,
            so.ConfirmedAt,
            so.PackedAt,
            so.ShippedAt,
            so.DeliveredAt,
            so.ReturnWindowClosesAt,
            so.CompletedAt,
            so.CancelledAt,
            so.CancellationReason,
            so.ShipmentId));
    }
}

internal sealed class FakeReturnRequestRepository : IReturnRequestRepository
{
    public List<ReturnRequest> Items { get; } = [];

    public Task<ReturnRequest?> GetByIdAsync(ReturnRequestId returnRequestId, CancellationToken cancellationToken) =>
        Task.FromResult(Items.FirstOrDefault(x => x.Id == returnRequestId));

    public Task<ReturnRequest?> GetActiveBySubOrderIdAsync(SubOrderId subOrderId, CancellationToken cancellationToken) =>
        Task.FromResult(Items.FirstOrDefault(x => x.SubOrderId == subOrderId && x.Status != ReturnStatus.Rejected));

    public Task AddAsync(ReturnRequest returnRequest, CancellationToken cancellationToken)
    {
        Items.Add(returnRequest);
        return Task.CompletedTask;
    }
}

internal sealed class FakeReturnReadRepository(FakeReturnRequestRepository writeRepo) : IReturnReadRepository
{
    public Task<ReturnRequestResponse?> GetByIdAsync(Guid returnRequestId, CancellationToken cancellationToken)
    {
        ReturnRequest? item = writeRepo.Items.FirstOrDefault(x => x.Id.Value == returnRequestId);
        return Task.FromResult(item is null ? null : ReturnRequestResponseMapper.From(item));
    }

    public Task<IReadOnlyList<ReturnRequestResponse>> ListVendorReturnsAsync(
        Guid storeId,
        string? statusFilter,
        int limit,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<ReturnRequestResponse> results =
        [
            .. writeRepo.Items
                .Where(x => x.StoreId == storeId
                    && (statusFilter is null || string.Equals(x.Status.ToString(), statusFilter, StringComparison.Ordinal)))
                .OrderByDescending(x => x.RequestedAt)
                .ThenByDescending(x => x.Id.Value)
                .Take(limit)
                .Select(ReturnRequestResponseMapper.From),
        ];
        return Task.FromResult(results);
    }
}
