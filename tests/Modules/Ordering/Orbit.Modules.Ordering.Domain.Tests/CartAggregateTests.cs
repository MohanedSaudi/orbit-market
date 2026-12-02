using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Ordering.Domain.Carts.Events;

namespace Orbit.Modules.Ordering.Domain.Tests;

public sealed class CartAggregateTests
{
    private readonly FakeTimeProvider _clock = new();

    [Fact]
    public void GuestAndBuyerCart_CreateWithExpectedTtlAndValidation()
    {
        Assert.Equal(CartErrors.GuestTokenRequired, Cart.CreateForGuest("  ", _clock).Error);
        Assert.Equal(CartErrors.InvalidTtl, Cart.CreateForGuest("guest-1", _clock, TimeSpan.Zero).Error);
        Assert.Equal(CartErrors.InvalidBuyerId, Cart.CreateForBuyer(Guid.Empty, _clock).Error);
        Assert.Equal(CartErrors.InvalidTtl, Cart.CreateForBuyer(Guid.CreateVersion7(), _clock, TimeSpan.Zero).Error);

        Cart guest = Cart.CreateForGuest("guest-token-1", _clock).Value;
        Assert.True(guest.IsGuest);
        Assert.Equal(CartStatus.Active, guest.Status);
        Assert.Equal(_clock.GetUtcNow().Add(Cart.DefaultGuestTtl), guest.ExpiresAt);

        Cart buyer = Cart.CreateForBuyer(Guid.CreateVersion7(), _clock).Value;
        Assert.False(buyer.IsGuest);
        Assert.Equal(_clock.GetUtcNow().Add(Cart.DefaultBuyerTtl), buyer.ExpiresAt);
    }

    [Fact]
    public void AddChangeRemoveItems_EnforcesQuantityAndLineLimits()
    {
        Cart cart = Cart.CreateForBuyer(Guid.CreateVersion7(), _clock).Value;
        Guid storeId = Guid.CreateVersion7();
        Guid sku1 = Guid.CreateVersion7();

        Assert.Equal(CartErrors.InvalidSkuId, cart.AddItem(Guid.Empty, storeId, Quantity.CreatePositive(1).Value, _clock).Error);
        Assert.Equal(CartErrors.InvalidStoreId, cart.AddItem(sku1, Guid.Empty, Quantity.CreatePositive(1).Value, _clock).Error);
        Assert.Equal(CartErrors.QuantityMustBePositive, cart.AddItem(sku1, storeId, Quantity.Zero, _clock).Error);

        Assert.True(cart.AddItem(sku1, storeId, Quantity.CreatePositive(2).Value, _clock).IsSuccess);
        Assert.Single(cart.Items);
        Assert.Equal(2, cart.Items[0].Quantity.Value);
        Assert.Single(cart.DomainEvents, e => e is CartItemAddedDomainEvent);

        // Adding same SKU increments quantity
        Assert.True(cart.AddItem(sku1, storeId, Quantity.CreatePositive(3).Value, _clock).IsSuccess);
        Assert.Single(cart.Items);
        Assert.Equal(5, cart.Items[0].Quantity.Value);

        // Exceeding MaxQuantityPerLine rejected
        Result overflow = cart.AddItem(sku1, storeId, Quantity.CreatePositive(Cart.MaxQuantityPerLine).Value, _clock);
        Assert.Equal(CartErrors.QuantityLimitExceeded, overflow.Error);

        // ChangeItemQuantity validates max and allows 0 to remove
        Assert.Equal(
            CartErrors.QuantityLimitExceeded,
            cart.ChangeItemQuantity(sku1, Quantity.CreatePositive(Cart.MaxQuantityPerLine + 1).Value, _clock).Error);
        Assert.True(cart.ChangeItemQuantity(sku1, Quantity.CreatePositive(4).Value, _clock).IsSuccess);
        Assert.Equal(4, cart.Items[0].Quantity.Value);

        Assert.True(cart.ChangeItemQuantity(sku1, Quantity.Zero, _clock).IsSuccess);
        Assert.Empty(cart.Items);

        // Removing missing SKU returns ItemNotFound
        Assert.Equal(CartErrors.ItemNotFound, cart.RemoveItem(sku1, _clock).Error);
        Assert.Equal(CartErrors.ItemNotFound, cart.ChangeItemQuantity(sku1, Quantity.CreatePositive(1).Value, _clock).Error);
    }

    [Fact]
    public void AddItem_ExceedingMaxDistinctItems_ReturnsError()
    {
        Cart cart = Cart.CreateForBuyer(Guid.CreateVersion7(), _clock).Value;
        Guid storeId = Guid.CreateVersion7();

        for (int i = 0; i < Cart.MaxDistinctItems; i++)
        {
            Assert.True(cart.AddItem(Guid.CreateVersion7(), storeId, Quantity.CreatePositive(1).Value, _clock).IsSuccess);
        }

        Result extra = cart.AddItem(Guid.CreateVersion7(), storeId, Quantity.CreatePositive(1).Value, _clock);
        Assert.True(extra.IsFailure);
        Assert.Equal(CartErrors.MaxDistinctItemsExceeded, extra.Error);
    }

    [Fact]
    public void Expiry_BlocksMutationsAndExpireIsIdempotent()
    {
        Cart guest = Cart.CreateForGuest("guest-exp", _clock).Value;
        Guid storeId = Guid.CreateVersion7();
        Guid skuId = Guid.CreateVersion7();

        Assert.True(guest.AddItem(skuId, storeId, Quantity.CreatePositive(1).Value, _clock).IsSuccess);

        // Premature expire fails
        Assert.Equal(CartErrors.NotExpiredYet, guest.Expire(_clock).Error);

        // Advance past 7-day guest TTL
        _clock.Advance(TimeSpan.FromDays(8));
        Assert.True(guest.IsExpired(_clock));

        // Mutating an expired cart returns CartExpired
        Assert.Equal(CartErrors.CartExpired, guest.AddItem(skuId, storeId, Quantity.CreatePositive(1).Value, _clock).Error);
        Assert.Equal(CartErrors.CartExpired, guest.ChangeItemQuantity(skuId, Quantity.CreatePositive(2).Value, _clock).Error);
        Assert.Equal(CartErrors.CartExpired, guest.RemoveItem(skuId, _clock).Error);

        // Expire transitions to Expired and is idempotent
        Assert.True(guest.Expire(_clock).IsSuccess);
        Assert.Equal(CartStatus.Expired, guest.Status);
        Assert.True(guest.Expire(_clock).IsSuccess);
    }

    [Fact]
    public void MergeFrom_CombinesItemsCapsQuantityMarksGuestMergedAndRaisesEvent()
    {
        Guid storeId = Guid.CreateVersion7();
        Guid sharedSku = Guid.CreateVersion7();
        Guid guestOnlySku = Guid.CreateVersion7();
        Guid buyerOnlySku = Guid.CreateVersion7();

        Cart guest = Cart.CreateForGuest("guest-merge", _clock).Value;
        Assert.True(guest.AddItem(sharedSku, storeId, Quantity.CreatePositive(60).Value, _clock).IsSuccess);
        Assert.True(guest.AddItem(guestOnlySku, storeId, Quantity.CreatePositive(2).Value, _clock).IsSuccess);

        Cart buyer = Cart.CreateForBuyer(Guid.CreateVersion7(), _clock).Value;
        Assert.True(buyer.AddItem(sharedSku, storeId, Quantity.CreatePositive(50).Value, _clock).IsSuccess);
        Assert.True(buyer.AddItem(buyerOnlySku, storeId, Quantity.CreatePositive(1).Value, _clock).IsSuccess);
        buyer.ClearDomainEvents();

        Result merged = buyer.MergeFrom(guest, _clock);

        Assert.True(merged.IsSuccess);
        Assert.Equal(CartStatus.Merged, guest.Status);
        Assert.Equal(3, buyer.Items.Count);
        Assert.Equal(Cart.MaxQuantityPerLine, buyer.Items.Single(i => i.SkuId == sharedSku).Quantity.Value);
        Assert.Equal(2, buyer.Items.Single(i => i.SkuId == guestOnlySku).Quantity.Value);
        Assert.Equal(1, buyer.Items.Single(i => i.SkuId == buyerOnlySku).Quantity.Value);
        Assert.Single(buyer.DomainEvents, e => e is CartMergedDomainEvent);

        // Re-merging an already-merged guest cart fails
        Assert.Equal(CartErrors.CartMerged, buyer.MergeFrom(guest, _clock).Error);

        // Mutating a merged cart fails
        Assert.Equal(CartErrors.CartMerged, guest.AddItem(Guid.CreateVersion7(), storeId, Quantity.CreatePositive(1).Value, _clock).Error);
    }

    [Fact]
    public void MergeFrom_RejectsInvalidSourceOrTargetCarts()
    {
        Cart buyer1 = Cart.CreateForBuyer(Guid.CreateVersion7(), _clock).Value;
        Cart buyer2 = Cart.CreateForBuyer(Guid.CreateVersion7(), _clock).Value;
        Cart guest1 = Cart.CreateForGuest("g1", _clock).Value;
        Cart guest2 = Cart.CreateForGuest("g2", _clock).Value;

        Assert.Equal(CartErrors.CannotMergeSameCart, buyer1.MergeFrom(buyer1, _clock).Error);
        Assert.Equal(CartErrors.SourceMustBeGuestCart, buyer1.MergeFrom(buyer2, _clock).Error);
        Assert.Equal(CartErrors.TargetMustBeBuyerCart, guest1.MergeFrom(guest2, _clock).Error);

        // Expired guest cart cannot be merged
        _clock.Advance(TimeSpan.FromDays(8));
        Assert.Equal(CartErrors.CartExpired, buyer1.MergeFrom(guest1, _clock).Error);
    }

    [Fact]
    public void Cart_AdditionalEdgeCasesAndEventProperties_AreCovered()
    {
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid skuId = Guid.CreateVersion7();

        Cart buyer = Cart.CreateForBuyer(buyerId, _clock).Value;
        Assert.Equal(buyer.Id, CartId.From(buyer.Id.Value));
        Assert.Equal(CartErrors.QuantityLimitExceeded, buyer.AddItem(skuId, storeId, Quantity.CreatePositive(Cart.MaxQuantityPerLine + 1).Value, _clock).Error);

        Assert.True(buyer.AddItem(skuId, storeId, Quantity.CreatePositive(2).Value, _clock).IsSuccess);
        CartItem item = Assert.Single(buyer.Items);
        Assert.Equal(item.Id, CartItemId.From(item.Id.Value));
        Assert.Equal(buyer.Id, item.CartId);
        Assert.Equal(storeId, item.StoreId);
        Assert.Equal(_clock.GetUtcNow(), item.AddedAt);
        Assert.Equal(_clock.GetUtcNow(), item.UpdatedAt);

        CartItemAddedDomainEvent added = Assert.IsType<CartItemAddedDomainEvent>(Assert.Single(buyer.DomainEvents));
        Assert.Equal(buyer.Id, added.CartId);
        Assert.Equal(skuId, added.SkuId);
        Assert.Equal(storeId, added.StoreId);
        Assert.Equal(2, added.Quantity);

        // RemoveItem succeeds on existing item
        Assert.True(buyer.RemoveItem(skuId, _clock).IsSuccess);
        Assert.Empty(buyer.Items);

        // MergeFrom exceeding MaxDistinctItems fails
        for (int i = 0; i < Cart.MaxDistinctItems; i++)
        {
            Assert.True(buyer.AddItem(Guid.CreateVersion7(), storeId, Quantity.CreatePositive(1).Value, _clock).IsSuccess);
        }

        Cart guest = Cart.CreateForGuest("guest-overflow", _clock).Value;
        Assert.True(guest.AddItem(Guid.CreateVersion7(), storeId, Quantity.CreatePositive(1).Value, _clock).IsSuccess);
        Assert.Equal(CartErrors.MaxDistinctItemsExceeded, buyer.MergeFrom(guest, _clock).Error);

        // MergeFrom emits event with accurate properties & Expire on merged guest fails
        Cart freshBuyer = Cart.CreateForBuyer(buyerId, _clock).Value;
        Assert.True(freshBuyer.MergeFrom(guest, _clock).IsSuccess);
        CartMergedDomainEvent mergedEvt = Assert.IsType<CartMergedDomainEvent>(Assert.Single(freshBuyer.DomainEvents));
        Assert.Equal(freshBuyer.Id, mergedEvt.TargetCartId);
        Assert.Equal(guest.Id, mergedEvt.SourceGuestCartId);
        Assert.Equal(buyerId, mergedEvt.BuyerId);
        Assert.Equal(1, mergedEvt.MergedItemCount);
        Assert.Equal(CartErrors.CartMerged, guest.Expire(_clock).Error);

        // Merge into expired buyer fails
        _clock.Advance(TimeSpan.FromDays(31));
        Cart newGuest = Cart.CreateForGuest("guest-fresh", _clock).Value;
        Assert.Equal(CartErrors.CartExpired, freshBuyer.MergeFrom(newGuest, _clock).Error);
    }
}
