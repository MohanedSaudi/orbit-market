using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Catalog.Domain.Products;

namespace Orbit.Modules.Catalog.Application.Products;

internal static class ProductDtoMapper
{
    public static ProductSummaryDto ToSummaryDto(Product product) =>
        new(
            product.Id.Value,
            product.StoreId,
            product.CategoryId.Value,
            new LocalizedTextDto(product.Title.Ar, product.Title.En),
            product.Description is null
                ? null
                : new LocalizedTextDto(product.Description.Ar, product.Description.En),
            product.Slug,
            product.Brand,
            product.Status.ToString(),
            new Dictionary<string, string>(product.Attributes, StringComparer.Ordinal),
            [
                .. product.Variants.Select(v => new VariantSummaryDto(
                    v.Id.Value,
                    product.Id.Value,
                    product.StoreId,
                    v.Sku,
                    new LocalizedTextDto(v.Title.Ar, v.Title.En),
                    new Dictionary<string, string>(v.Attributes, StringComparer.Ordinal),
                    v.IsActive)),
            ],
            [
                .. product.Media.Select(m => new ProductMediaDto(
                    m.Id.Value,
                    m.StorageKey,
                    m.ContentType,
                    m.AltText,
                    m.DisplayOrder,
                    m.IsPrimary)),
            ]);
}
