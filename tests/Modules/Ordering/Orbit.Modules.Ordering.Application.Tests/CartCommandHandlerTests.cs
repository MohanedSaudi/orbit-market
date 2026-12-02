using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Carts;
using Orbit.Modules.Ordering.Application.Carts.AddCartItem;
using Orbit.Modules.Ordering.Application.Carts.ChangeCartItemQuantity;
using Orbit.Modules.Ordering.Application.Carts.ExpireCarts;
using Orbit.Modules.Ordering.Application.Carts.GetCart;
using Orbit.Modules.Ordering.Application.Carts.MergeCart;
using Orbit.Modules.Ordering.Application.Carts.RemoveCartItem;
using Orbit.Modules.Ordering.Domain.Carts;

namespace Orbit.Modules.Ordering.Application.Tests;

public sealed class CartCommandHandlerTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(BaseTime);
    private readonly FakeCartRepository _cartRepo = new();
    private readonly FakeCartReadRepository _readRepo;
    private readonly FakePricingApi _pricingApi = new();

    public CartCommandHandlerTests()
    {
        _readRepo = new FakeCartReadRepository(_cartRepo);
    }

    [Fact]
    public async Task GuestCart_AddUpdateRemoveAndGet_ManagesItemsWithPrices()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid storeId = Guid.CreateVersion7();
        Guid sku1 = Guid.CreateVersion7();
        Guid sku2 = Guid.CreateVersion7();
        const string guestToken = "guest-cookie-token-001";

        _pricingApi.SetPrice(sku1, storeId, 15_000, "EGP");
        _pricingApi.SetPrice(sku2, storeId, 25_000, "EGP");

        var addHandler = new AddCartItemCommandHandler(
            _cartRepo, _pricingApi, _clock, NullLogger<AddCartItemCommandHandler>.Instance);
        var changeHandler = new ChangeCartItemQuantityCommandHandler(
            _cartRepo, _pricingApi, _clock, NullLogger<ChangeCartItemQuantityCommandHandler>.Instance);
        var removeHandler = new RemoveCartItemCommandHandler(
            _cartRepo, _pricingApi, _clock, NullLogger<RemoveCartItemCommandHandler>.Instance);
        var getHandler = new GetCartQueryHandler(_readRepo, _pricingApi, _clock);

        Result<CartResponse> added1 = await addHandler.HandleAsync(
            new AddCartItemCommand(null, guestToken, sku1, storeId, 2), ct);
        Assert.True(added1.IsSuccess);
        Assert.True(added1.Value.IsGuest);
        Assert.Single(added1.Value.Items);
        Assert.Equal(30_000, added1.Value.SubtotalMinorUnits);

        Result<CartResponse> added2 = await addHandler.HandleAsync(
            new AddCartItemCommand(null, guestToken, sku2, storeId, 1), ct);
        Assert.True(added2.IsSuccess);
        Assert.Equal(2, added2.Value.Items.Count);
        Assert.Equal(55_000, added2.Value.SubtotalMinorUnits);

        Result<CartResponse> updated = await changeHandler.HandleAsync(
            new ChangeCartItemQuantityCommand(null, guestToken, sku1, 3), ct);
        Assert.True(updated.IsSuccess);
        Assert.Equal(3, updated.Value.Items.Single(i => i.SkuId == sku1).Quantity);
        Assert.Equal(70_000, updated.Value.SubtotalMinorUnits);

        Result<CartResponse> removed = await removeHandler.HandleAsync(
            new RemoveCartItemCommand(null, guestToken, sku2), ct);
        Assert.True(removed.IsSuccess);
        Assert.Single(removed.Value.Items);
        Assert.Equal(45_000, removed.Value.SubtotalMinorUnits);

        // Zero quantity removes the item
        Result<CartResponse> cleared = await changeHandler.HandleAsync(
            new ChangeCartItemQuantityCommand(null, guestToken, sku1, 0), ct);
        Assert.True(cleared.IsSuccess);
        Assert.Empty(cleared.Value.Items);

        Result<CartResponse> fetched = await getHandler.HandleAsync(new GetCartQuery(null, guestToken), ct);
        Assert.True(fetched.IsSuccess);
        Assert.Empty(fetched.Value.Items);
        Assert.Equal(0, fetched.Value.SubtotalMinorUnits);
    }

    [Fact]
    public async Task AuthenticatedBuyerCart_AddAndGet_IsolatesByBuyerId()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid buyerId = Guid.CreateVersion7();
        Guid otherBuyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid skuId = Guid.CreateVersion7();
        _pricingApi.SetPrice(skuId, storeId, 12_500, "EGP");

        var addHandler = new AddCartItemCommandHandler(
            _cartRepo, _pricingApi, _clock, NullLogger<AddCartItemCommandHandler>.Instance);
        var getHandler = new GetCartQueryHandler(_readRepo, _pricingApi, _clock);

        Result<CartResponse> added = await addHandler.HandleAsync(
            new AddCartItemCommand(buyerId, null, skuId, storeId, 2), ct);
        Assert.True(added.IsSuccess);
        Assert.False(added.Value.IsGuest);
        Assert.Equal(25_000, added.Value.SubtotalMinorUnits);

        Result<CartResponse> other = await getHandler.HandleAsync(new GetCartQuery(otherBuyerId, null), ct);
        Assert.True(other.IsSuccess);
        Assert.Null(other.Value.CartId);
        Assert.Empty(other.Value.Items);
    }

    [Fact]
    public async Task MergeCart_CombinesGuestAndBuyerWithoutDuplicates_AndRefreshesPrices()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid sharedSku = Guid.CreateVersion7();
        Guid guestOnlySku = Guid.CreateVersion7();
        Guid buyerOnlySku = Guid.CreateVersion7();
        const string guestToken = "guest-merge-token-123";

        // Initial prices when items were added
        _pricingApi.SetPrice(sharedSku, storeId, 10_000, "EGP");
        _pricingApi.SetPrice(guestOnlySku, storeId, 20_000, "EGP");
        _pricingApi.SetPrice(buyerOnlySku, storeId, 5_000, "EGP");

        var addHandler = new AddCartItemCommandHandler(
            _cartRepo, _pricingApi, _clock, NullLogger<AddCartItemCommandHandler>.Instance);

        await addHandler.HandleAsync(new AddCartItemCommand(null, guestToken, sharedSku, storeId, 2), ct);
        await addHandler.HandleAsync(new AddCartItemCommand(null, guestToken, guestOnlySku, storeId, 1), ct);
        await addHandler.HandleAsync(new AddCartItemCommand(buyerId, null, sharedSku, storeId, 3), ct);
        await addHandler.HandleAsync(new AddCartItemCommand(buyerId, null, buyerOnlySku, storeId, 1), ct);

        // Prices change before buyer signs in and merges
        _pricingApi.SetPrice(sharedSku, storeId, 11_000, "EGP");
        _pricingApi.SetPrice(guestOnlySku, storeId, 18_500, "EGP");
        int callsBeforeMerge = _pricingApi.GetSkuPricesCallCount;

        var mergeHandler = new MergeCartCommandHandler(
            _cartRepo, _pricingApi, _clock, NullLogger<MergeCartCommandHandler>.Instance);

        Result<CartResponse> merged = await mergeHandler.HandleAsync(
            new MergeCartCommand(buyerId, guestToken), ct);

        Assert.True(merged.IsSuccess);
        Assert.Equal(callsBeforeMerge + 1, _pricingApi.GetSkuPricesCallCount);
        Assert.False(merged.Value.IsGuest);
        Assert.Equal(3, merged.Value.Items.Count);

        CartItemResponse sharedItem = merged.Value.Items.Single(i => i.SkuId == sharedSku);
        Assert.Equal(5, sharedItem.Quantity);
        Assert.Equal(11_000, sharedItem.UnitPriceMinorUnits);
        Assert.Equal(55_000, sharedItem.LineTotalMinorUnits);

        CartItemResponse guestItem = merged.Value.Items.Single(i => i.SkuId == guestOnlySku);
        Assert.Equal(1, guestItem.Quantity);
        Assert.Equal(18_500, guestItem.UnitPriceMinorUnits);

        // Subtotal = 5*11_000 + 1*18_500 + 1*5_000 = 78_500
        Assert.Equal(78_500, merged.Value.SubtotalMinorUnits);
        Assert.Equal(CartStatus.Merged, _cartRepo.Carts.Single(c => c.GuestToken == guestToken).Status);
    }

    [Fact]
    public async Task MergeCart_WhenNoGuestCartExists_IdempotentlyReturnsRefreshedBuyerCart()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid skuId = Guid.CreateVersion7();
        _pricingApi.SetPrice(skuId, storeId, 9_000, "EGP");

        var addHandler = new AddCartItemCommandHandler(
            _cartRepo, _pricingApi, _clock, NullLogger<AddCartItemCommandHandler>.Instance);
        await addHandler.HandleAsync(new AddCartItemCommand(buyerId, null, skuId, storeId, 2), ct);

        _pricingApi.SetPrice(skuId, storeId, 9_500, "EGP");
        var mergeHandler = new MergeCartCommandHandler(
            _cartRepo, _pricingApi, _clock, NullLogger<MergeCartCommandHandler>.Instance);

        Result<CartResponse> merged = await mergeHandler.HandleAsync(
            new MergeCartCommand(buyerId, "missing-guest-token"), ct);

        Assert.True(merged.IsSuccess);
        Assert.Single(merged.Value.Items);
        Assert.Equal(19_000, merged.Value.SubtotalMinorUnits);
    }

    [Fact]
    public async Task MergeCart_WhenGuestCartExpired_ReturnsConflict()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid skuId = Guid.CreateVersion7();
        const string guestToken = "expired-guest-token";

        var addHandler = new AddCartItemCommandHandler(
            _cartRepo, _pricingApi, _clock, NullLogger<AddCartItemCommandHandler>.Instance);
        await addHandler.HandleAsync(new AddCartItemCommand(null, guestToken, skuId, storeId, 1), ct);

        _clock.Advance(TimeSpan.FromDays(8));

        var mergeHandler = new MergeCartCommandHandler(
            _cartRepo, _pricingApi, _clock, NullLogger<MergeCartCommandHandler>.Instance);
        Result<CartResponse> result = await mergeHandler.HandleAsync(
            new MergeCartCommand(buyerId, guestToken), ct);

        Assert.True(result.IsFailure);
        Assert.Equal(CartErrors.CartExpired, result.Error);
    }

    [Fact]
    public async Task ExpireCartsCommandHandler_ExpiresOnlyStaleCartsViaTimeProvider()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Cart guestCart = Cart.CreateForGuest("stale-guest", _clock).Value;
        Cart buyerCart = Cart.CreateForBuyer(Guid.CreateVersion7(), _clock).Value;
        await _cartRepo.AddAsync(guestCart, ct);
        await _cartRepo.AddAsync(buyerCart, ct);

        var claimer = new FakeExpiredCartBatchClaimer(_cartRepo);
        var handler = new ExpireCartsCommandHandler(
            claimer, _clock, NullLogger<ExpireCartsCommandHandler>.Instance);

        // Before TTL: nothing expires
        Result<ExpireCartsResult> early = await handler.HandleAsync(new ExpireCartsCommand(100), ct);
        Assert.True(early.IsSuccess);
        Assert.Equal(0, early.Value.ExpiredCount);

        // After 8 days: guest (7d) expires, buyer (30d) stays active
        _clock.Advance(TimeSpan.FromDays(8));
        Result<ExpireCartsResult> firstPass = await handler.HandleAsync(new ExpireCartsCommand(100), ct);
        Assert.True(firstPass.IsSuccess);
        Assert.Equal(1, firstPass.Value.ExpiredCount);
        Assert.Equal(CartStatus.Expired, guestCart.Status);
        Assert.Equal(CartStatus.Active, buyerCart.Status);

        // After 31 total days: buyer cart expires too
        _clock.Advance(TimeSpan.FromDays(23));
        Result<ExpireCartsResult> secondPass = await handler.HandleAsync(new ExpireCartsCommand(100), ct);
        Assert.True(secondPass.IsSuccess);
        Assert.Equal(1, secondPass.Value.ExpiredCount);
        Assert.Equal(CartStatus.Expired, buyerCart.Status);
    }

    [Fact]
    public void Validators_RejectInvalidInputs()
    {
        var addValidator = new AddCartItemCommandValidator();
        Assert.False(addValidator.Validate(new AddCartItemCommand(null, null, Guid.CreateVersion7(), Guid.CreateVersion7(), 1)).IsValid);
        Assert.False(addValidator.Validate(new AddCartItemCommand(Guid.CreateVersion7(), "both", Guid.CreateVersion7(), Guid.CreateVersion7(), 1)).IsValid);
        Assert.False(addValidator.Validate(new AddCartItemCommand(Guid.CreateVersion7(), null, Guid.Empty, Guid.CreateVersion7(), 1)).IsValid);
        Assert.False(addValidator.Validate(new AddCartItemCommand(Guid.CreateVersion7(), null, Guid.CreateVersion7(), Guid.CreateVersion7(), 100)).IsValid);

        var qtyValidator = new ChangeCartItemQuantityCommandValidator();
        Assert.False(qtyValidator.Validate(new ChangeCartItemQuantityCommand(null, "g1", Guid.CreateVersion7(), -1)).IsValid);
        Assert.True(qtyValidator.Validate(new ChangeCartItemQuantityCommand(null, "g1", Guid.CreateVersion7(), 0)).IsValid);

        var removeValidator = new RemoveCartItemCommandValidator();
        Assert.False(removeValidator.Validate(new RemoveCartItemCommand(null, null, Guid.CreateVersion7())).IsValid);

        var mergeValidator = new MergeCartCommandValidator();
        Assert.False(mergeValidator.Validate(new MergeCartCommand(Guid.Empty, "g1")).IsValid);
        Assert.True(mergeValidator.Validate(new MergeCartCommand(Guid.CreateVersion7(), null)).IsValid);

        var expireValidator = new ExpireCartsCommandValidator();
        Assert.False(expireValidator.Validate(new ExpireCartsCommand(0)).IsValid);
        Assert.True(expireValidator.Validate(new ExpireCartsCommand(100)).IsValid);
    }
}
