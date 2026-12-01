using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Catalog.Domain.Products;

internal static class ProductErrors
{
    public static readonly Error StoreRequired = Error.Validation(
        "Catalog.Product.StoreRequired",
        "Store id is required.");

    public static readonly Error CategoryRequired = Error.Validation(
        "Catalog.Product.CategoryRequired",
        "Category id is required.");

    public static readonly Error CategoryMismatch = Error.Validation(
        "Catalog.Product.CategoryMismatch",
        "Provided category does not match the product's assigned category.");

    public static readonly Error CategoryInactive = Error.Conflict(
        "Catalog.Product.CategoryInactive",
        "Products cannot be submitted into an inactive category.");

    public static readonly Error TitleRequired = Error.Validation(
        "Catalog.Product.TitleRequired",
        "Product title is required.");

    public static readonly Error CompleteTitleRequired = Error.Validation(
        "Catalog.Product.CompleteTitleRequired",
        "Published products must have both Arabic and English titles.");

    public static readonly Error SlugRequired = Error.Validation(
        "Catalog.Product.SlugRequired",
        $"Product slug is required and cannot exceed {Product.MaxSlugLength} characters.");

    public static readonly Error InvalidSlug = Error.Validation(
        "Catalog.Product.InvalidSlug",
        "Product slug must contain only lowercase ASCII letters, digits, and hyphens.");

    public static readonly Error BrandTooLong = Error.Validation(
        "Catalog.Product.BrandTooLong",
        $"Brand cannot exceed {Product.MaxBrandLength} characters.");

    public static readonly Error VariantSkuRequired = Error.Validation(
        "Catalog.Variant.SkuRequired",
        $"Variant SKU is required and cannot exceed {Variant.MaxSkuLength} characters.");

    public static readonly Error VariantTitleRequired = Error.Validation(
        "Catalog.Variant.TitleRequired",
        "Variant Arabic and English titles are both required.");

    public static readonly Error VariantNotFound = Error.NotFound(
        "Catalog.Variant.NotFound",
        "Variant was not found on this product.");

    public static readonly Error ActiveVariantRequired = Error.Conflict(
        "Catalog.Product.ActiveVariantRequired",
        "A submitted or published product must retain at least one active variant.");

    public static readonly Error InvalidMediaStorageKey = Error.Validation(
        "Catalog.Media.InvalidStorageKey",
        $"Media storage key is required and cannot exceed {ProductMedia.MaxStorageKeyLength} characters.");

    public static readonly Error InvalidMediaContentType = Error.Validation(
        "Catalog.Media.InvalidContentType",
        $"Media content type is required and cannot exceed {ProductMedia.MaxContentTypeLength} characters.");

    public static readonly Error InvalidMediaDisplayOrder = Error.Validation(
        "Catalog.Media.InvalidDisplayOrder",
        "Media display order must be zero or positive.");

    public static readonly Error MediaAltTextTooLong = Error.Validation(
        "Catalog.Media.AltTextTooLong",
        $"Media alt text cannot exceed {ProductMedia.MaxAltTextLength} characters.");

    public static readonly Error MediaNotFound = Error.NotFound(
        "Catalog.Media.NotFound",
        "Media item was not found on this product.");

    public static readonly Error ReviewerRequired = Error.Validation(
        "Catalog.Product.ReviewerRequired",
        "Reviewer user id is required.");

    public static readonly Error RejectionReasonRequired = Error.Validation(
        "Catalog.Product.RejectionReasonRequired",
        $"Rejection reason is required and cannot exceed {Product.MaxReasonLength} characters.");

    public static readonly Error UnpublishReasonRequired = Error.Validation(
        "Catalog.Product.UnpublishReasonRequired",
        $"Unpublish reason is required and cannot exceed {Product.MaxReasonLength} characters.");

    public static readonly Error InvalidStateTransition = Error.Conflict(
        "Catalog.Product.InvalidStateTransition",
        "The requested transition is not allowed from the product's current status.");

    public static Error DuplicateVariantSku(string sku) => Error.Conflict(
        "Catalog.Variant.DuplicateSku",
        $"Variant SKU '{sku}' already exists on this product.");

    public static Error InvalidLocalizedText(IReadOnlyDictionary<string, IReadOnlyList<string>> validationErrors) =>
        Error.Validation(
            "Catalog.LocalizedText.Invalid",
            "Localized text failed bilingual validation.",
            validationErrors);

    public static Error SubmissionValidationFailed(IReadOnlyDictionary<string, IReadOnlyList<string>> validationErrors) =>
        Error.Validation(
            "Catalog.Product.SubmissionValidationFailed",
            "Product cannot be submitted until all bilingual titles, variants, and mandatory category attributes are complete.",
            validationErrors);
}
