using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ordering.Domain.Carts;

internal static class CartErrors
{
    public static readonly Error InvalidBuyerId =
        Error.Validation("Cart.InvalidBuyerId", "Buyer identifier must be a non-empty GUID.");

    public static readonly Error GuestTokenRequired =
        Error.Validation("Cart.GuestTokenRequired", "Guest token is required for a guest cart.");

    public static readonly Error InvalidTtl =
        Error.Validation("Cart.InvalidTtl", "Cart lifetime must be greater than zero.");

    public static readonly Error InvalidSkuId =
        Error.Validation("Cart.InvalidSkuId", "SKU identifier must be a non-empty GUID.");

    public static readonly Error InvalidStoreId =
        Error.Validation("Cart.InvalidStoreId", "Store identifier must be a non-empty GUID.");

    public static readonly Error QuantityMustBePositive =
        Error.Validation("Cart.QuantityMustBePositive", "Item quantity must be at least 1.");

    public static readonly Error QuantityLimitExceeded =
        Error.Validation("Cart.QuantityLimitExceeded", $"Item quantity cannot exceed {Cart.MaxQuantityPerLine}.");

    public static readonly Error MaxDistinctItemsExceeded =
        Error.Validation("Cart.MaxDistinctItemsExceeded", $"Cart cannot contain more than {Cart.MaxDistinctItems} distinct items.");

    public static readonly Error ItemNotFound =
        Error.NotFound("Cart.ItemNotFound", "The requested SKU is not in the cart.");

    public static readonly Error CartExpired =
        Error.Conflict("Cart.Expired", "Cannot modify an expired cart.");

    public static readonly Error CartMerged =
        Error.Conflict("Cart.Merged", "Cannot modify or re-merge a cart that has already been merged.");

    public static readonly Error NotExpiredYet =
        Error.Conflict("Cart.NotExpiredYet", "Cart has not reached its expiration timestamp yet.");

    public static readonly Error CannotMergeSameCart =
        Error.Conflict("Cart.CannotMergeSameCart", "Cannot merge a cart into itself.");

    public static readonly Error SourceMustBeGuestCart =
        Error.Validation("Cart.SourceMustBeGuestCart", "Only a guest cart can be merged into a buyer cart.");

    public static readonly Error TargetMustBeBuyerCart =
        Error.Validation("Cart.TargetMustBeBuyerCart", "Target cart for merge must belong to an authenticated buyer.");
}
