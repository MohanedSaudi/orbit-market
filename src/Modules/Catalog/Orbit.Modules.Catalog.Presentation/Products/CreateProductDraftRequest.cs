namespace Orbit.Modules.Catalog.Presentation.Products;

internal sealed record ProductVariantRequest(
    string Sku,
    string TitleAr,
    string TitleEn,
    IReadOnlyDictionary<string, string>? Attributes);

internal sealed record CreateProductDraftRequest(
    Guid CategoryId,
    string? TitleAr,
    string? TitleEn,
    string Slug,
    string? DescriptionAr,
    string? DescriptionEn,
    string? Brand,
    IReadOnlyDictionary<string, string>? Attributes,
    IReadOnlyList<ProductVariantRequest>? Variants);
