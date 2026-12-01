using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Catalog.Application.Products;

internal static class ProductUseCaseErrors
{
    public const string SubmissionValidationFailedCode = "Catalog.Product.SubmissionValidationFailed";

    public static readonly Error ProductNotFound = Error.NotFound(
        "Catalog.Product.NotFound",
        "Product was not found.");

    public static readonly Error CategoryNotFound = Error.NotFound(
        "Catalog.Product.CategoryNotFound",
        "Assigned category was not found.");

    public static readonly Error SlugAlreadyExists = Error.Conflict(
        "Catalog.Product.SlugAlreadyExists",
        "A product with the specified slug already exists in this store.");

    public static readonly Error StoreNotActive = Error.Conflict(
        "Catalog.Store.NotActive",
        "Store is not active and cannot create, edit, or submit products.");

    public static readonly Error UnauthorizedStoreAction = Error.Forbidden(
        "Catalog.Store.UnauthorizedAction",
        "You are not an active member of this store.");
}
