using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Application.Products.CreateProductDraft;

internal sealed record ProductVariantInput(
    string Sku,
    string TitleAr,
    string TitleEn,
    IReadOnlyDictionary<string, string>? Attributes);

internal sealed record CreateProductDraftCommand(
    Guid StoreId,
    Guid ActorUserId,
    Guid CategoryId,
    string? TitleAr,
    string? TitleEn,
    string Slug,
    string? DescriptionAr,
    string? DescriptionEn,
    string? Brand,
    IReadOnlyDictionary<string, string>? Attributes,
    IReadOnlyList<ProductVariantInput>? Variants) : ICommand<ProductSummaryDto>;
