using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Carts.Events;

namespace Orbit.Modules.Ordering.Domain.Carts;

internal sealed class Cart : AggregateRoot<CartId>
{
    public const int MaxQuantityPerLine = 99;
    public const int MaxDistinctItems = 50;

    public static readonly TimeSpan DefaultGuestTtl = TimeSpan.FromDays(7);
    public static readonly TimeSpan DefaultBuyerTtl = TimeSpan.FromDays(30);

    private readonly List<CartItem> _items = [];

    private Cart(
        CartId id,
        Guid? buyerId,
        string? guestToken,
        DateTimeOffset now,
        TimeSpan ttl)
        : base(id)
    {
        BuyerId = buyerId;
        GuestToken = guestToken;
        Status = CartStatus.Active;
        CreatedAt = now;
        UpdatedAt = now;
        ExpiresAt = now.Add(ttl);
    }

    private Cart()
    {
    }

    public Guid? BuyerId { get; private set; }

    public string? GuestToken { get; private set; }

    public CartStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public bool IsGuest => BuyerId is null;

    public IReadOnlyList<CartItem> Items => _items.AsReadOnly();

    public static Result<Cart> CreateForGuest(
        string guestToken,
        TimeProvider timeProvider,
        TimeSpan? ttl = null)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (string.IsNullOrWhiteSpace(guestToken))
        {
            return CartErrors.GuestTokenRequired;
        }

        TimeSpan lifetime = ttl ?? DefaultGuestTtl;
        if (lifetime <= TimeSpan.Zero)
        {
            return CartErrors.InvalidTtl;
        }

        return Result.Success(new Cart(
            CartId.New(timeProvider),
            buyerId: null,
            guestToken: guestToken.Trim(),
            timeProvider.GetUtcNow(),
            lifetime));
    }

    public static Result<Cart> CreateForBuyer(
        Guid buyerId,
        TimeProvider timeProvider,
        TimeSpan? ttl = null)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (buyerId == Guid.Empty)
        {
            return CartErrors.InvalidBuyerId;
        }

        TimeSpan lifetime = ttl ?? DefaultBuyerTtl;
        if (lifetime <= TimeSpan.Zero)
        {
            return CartErrors.InvalidTtl;
        }

        return Result.Success(new Cart(
            CartId.New(timeProvider),
            buyerId: buyerId,
            guestToken: null,
            timeProvider.GetUtcNow(),
            lifetime));
    }

    public bool IsExpired(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        return Status == CartStatus.Expired || timeProvider.GetUtcNow() >= ExpiresAt;
    }

    public Result AddItem(Guid skuId, Guid storeId, Quantity quantity, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(quantity);
        ArgumentNullException.ThrowIfNull(timeProvider);

        Result activeCheck = EnsureModifiable(timeProvider);
        if (activeCheck.IsFailure)
        {
            return activeCheck;
        }

        if (skuId == Guid.Empty)
        {
            return CartErrors.InvalidSkuId;
        }

        if (storeId == Guid.Empty)
        {
            return CartErrors.InvalidStoreId;
        }

        if (quantity.IsZero)
        {
            return CartErrors.QuantityMustBePositive;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        CartItem? existing = _items.Find(item => item.SkuId == skuId);

        if (existing is not null)
        {
            Result<Quantity> combined = existing.Quantity.Add(quantity);
            if (combined.IsFailure || combined.Value.Value > MaxQuantityPerLine)
            {
                return CartErrors.QuantityLimitExceeded;
            }

            existing.UpdateQuantity(combined.Value, now);
            Touch(now);
            RaiseDomainEvent(new CartItemAddedDomainEvent(Id, skuId, storeId, existing.Quantity.Value, timeProvider));
            return Result.Success();
        }

        if (quantity.Value > MaxQuantityPerLine)
        {
            return CartErrors.QuantityLimitExceeded;
        }

        if (_items.Count >= MaxDistinctItems)
        {
            return CartErrors.MaxDistinctItemsExceeded;
        }

        _items.Add(CartItem.Create(Id, skuId, storeId, quantity, timeProvider));
        Touch(now);
        RaiseDomainEvent(new CartItemAddedDomainEvent(Id, skuId, storeId, quantity.Value, timeProvider));
        return Result.Success();
    }

    public Result ChangeItemQuantity(Guid skuId, Quantity newQuantity, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(newQuantity);
        ArgumentNullException.ThrowIfNull(timeProvider);

        Result activeCheck = EnsureModifiable(timeProvider);
        if (activeCheck.IsFailure)
        {
            return activeCheck;
        }

        CartItem? existing = _items.Find(item => item.SkuId == skuId);
        if (existing is null)
        {
            return CartErrors.ItemNotFound;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (newQuantity.IsZero)
        {
            _items.Remove(existing);
            Touch(now);
            return Result.Success();
        }

        if (newQuantity.Value > MaxQuantityPerLine)
        {
            return CartErrors.QuantityLimitExceeded;
        }

        existing.UpdateQuantity(newQuantity, now);
        Touch(now);
        return Result.Success();
    }

    public Result RemoveItem(Guid skuId, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        Result activeCheck = EnsureModifiable(timeProvider);
        if (activeCheck.IsFailure)
        {
            return activeCheck;
        }

        CartItem? existing = _items.Find(item => item.SkuId == skuId);
        if (existing is null)
        {
            return CartErrors.ItemNotFound;
        }

        _items.Remove(existing);
        Touch(timeProvider.GetUtcNow());
        return Result.Success();
    }

    public Result MergeFrom(Cart guestCart, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(guestCart);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (ReferenceEquals(this, guestCart) || Id == guestCart.Id)
        {
            return CartErrors.CannotMergeSameCart;
        }

        if (IsGuest)
        {
            return CartErrors.TargetMustBeBuyerCart;
        }

        if (!guestCart.IsGuest)
        {
            return CartErrors.SourceMustBeGuestCart;
        }

        Result targetCheck = EnsureModifiable(timeProvider);
        if (targetCheck.IsFailure)
        {
            return targetCheck;
        }

        Result sourceCheck = guestCart.EnsureModifiable(timeProvider);
        if (sourceCheck.IsFailure)
        {
            return sourceCheck;
        }

        int newDistinctCount = guestCart._items.Count(guestItem => _items.All(existing => existing.SkuId != guestItem.SkuId));
        if (_items.Count + newDistinctCount > MaxDistinctItems)
        {
            return CartErrors.MaxDistinctItemsExceeded;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        foreach (CartItem guestItem in guestCart._items)
        {
            CartItem? existing = _items.Find(item => item.SkuId == guestItem.SkuId);
            if (existing is not null)
            {
                int capped = Math.Min(MaxQuantityPerLine, existing.Quantity.Value + guestItem.Quantity.Value);
                existing.UpdateQuantity(Quantity.CreatePositive(capped).Value, now);
            }
            else
            {
                _items.Add(CartItem.Create(Id, guestItem.SkuId, guestItem.StoreId, guestItem.Quantity, timeProvider));
            }
        }

        guestCart.MarkMerged(now);
        Touch(now);
        RaiseDomainEvent(new CartMergedDomainEvent(Id, guestCart.Id, BuyerId!.Value, guestCart._items.Count, timeProvider));
        return Result.Success();
    }

    public Result Expire(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == CartStatus.Expired)
        {
            return Result.Success();
        }

        if (Status == CartStatus.Merged)
        {
            return CartErrors.CartMerged;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (now < ExpiresAt)
        {
            return CartErrors.NotExpiredYet;
        }

        Status = CartStatus.Expired;
        UpdatedAt = now;
        return Result.Success();
    }

    private Result EnsureModifiable(TimeProvider timeProvider)
    {
        if (Status == CartStatus.Merged)
        {
            return CartErrors.CartMerged;
        }

        if (IsExpired(timeProvider))
        {
            return CartErrors.CartExpired;
        }

        return Result.Success();
    }

    private void MarkMerged(DateTimeOffset now)
    {
        Status = CartStatus.Merged;
        UpdatedAt = now;
    }

    private void Touch(DateTimeOffset now)
    {
        UpdatedAt = now;
        ExpiresAt = now.Add(IsGuest ? DefaultGuestTtl : DefaultBuyerTtl);
    }
}
