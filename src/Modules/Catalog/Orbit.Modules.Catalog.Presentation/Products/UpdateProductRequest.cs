namespace Orbit.Modules.Catalog.Presentation.Products;

internal sealed record ProductVariantUpdateRequest(
    Guid? VariantId,
    string Sku,
    string TitleAr,
    string TitleEn,
    IReadOnlyDictionary<string, string>? Attributes);

internal sealed record UpdateProductRequest(
    Guid CategoryId,
    string? TitleAr,
    string? TitleEn,
    string Slug,
    string? DescriptionAr,
    string? DescriptionEn,
    string? Brand,
    IReadOnlyDictionary<string, string>? Attributes,
    IReadOnlyList<ProductVariantUpdateRequest>? Variants);
