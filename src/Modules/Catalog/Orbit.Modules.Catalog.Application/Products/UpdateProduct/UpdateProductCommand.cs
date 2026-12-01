using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Catalog.Application.Products.UpdateProduct;

internal sealed record ProductVariantUpdateInput(
    Guid? VariantId,
    string Sku,
    string TitleAr,
    string TitleEn,
    IReadOnlyDictionary<string, string>? Attributes);

internal sealed record UpdateProductCommand(
    Guid ProductId,
    Guid ActorUserId,
    Guid CategoryId,
    string? TitleAr,
    string? TitleEn,
    string Slug,
    string? DescriptionAr,
    string? DescriptionEn,
    string? Brand,
    IReadOnlyDictionary<string, string>? Attributes,
    IReadOnlyList<ProductVariantUpdateInput>? Variants) : ICommand;
