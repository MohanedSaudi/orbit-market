using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Domain.PriceLists;

internal static class PriceErrors
{
    public static readonly Error InvalidStoreId = Error.Validation(
        "Pricing.InvalidStoreId",
        "Store ID cannot be empty.");

    public static readonly Error InvalidSkuCode = Error.Validation(
        "Pricing.InvalidSkuCode",
        "SKU code is required.");

    public static readonly Error UnsupportedCurrency = Error.Validation(
        "Pricing.UnsupportedCurrency",
        "Release 1 pricing supports EGP only.");

    public static readonly Error InvalidUnitPrice = Error.Validation(
        "Pricing.InvalidUnitPrice",
        "Unit price must be greater than zero.");

    public static readonly Error InvalidTaxRate = Error.Validation(
        "Pricing.InvalidTaxRate",
        "Tax rate must be at least 0 and less than 1.");

    public static readonly Error InvalidCommissionRate = Error.Validation(
        "Pricing.InvalidCommissionRate",
        "Commission rate must be at least 0 and less than 1.");

    public static readonly Error PriceListNotFound = Error.NotFound(
        "Pricing.PriceListNotFound",
        "Price list was not found.");

    public static readonly Error SkuNotFound = Error.NotFound(
        "Pricing.SkuNotFound",
        "No price entry was found for the requested SKU.");

    public static readonly Error SkuNotPriced = Error.Conflict(
        "Pricing.SkuNotPriced",
        "SKU does not have an active EGP price configured.");

    public static readonly Error EmptyCart = Error.Validation(
        "Pricing.EmptyCart",
        "Cart must contain at least one line item.");

    public static readonly Error InvalidQuantity = Error.Validation(
        "Pricing.InvalidQuantity",
        "Cart line quantity must be at least 1.");

    public static readonly Error DuplicateSkuInCart = Error.Validation(
        "Pricing.DuplicateSkuInCart",
        "Cart contains duplicate SKU lines.");

    public static readonly Error UnauthorizedStoreAction = Error.Forbidden(
        "Pricing.UnauthorizedStoreAction",
        "Actor is not authorized to modify prices for this store.");
}
