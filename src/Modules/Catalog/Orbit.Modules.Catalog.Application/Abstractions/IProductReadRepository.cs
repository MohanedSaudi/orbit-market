using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Application.Abstractions;

internal sealed record VendorProductListItem(
    Guid ProductId,
    Guid StoreId,
    Guid CategoryId,
    LocalizedTextDto Title,
    string Slug,
    string? Brand,
    string Status,
    int VariantCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

internal interface IProductReadRepository
{
    Task<ProductSummaryDto?> GetByIdAsync(Guid productId, CancellationToken cancellationToken);

    Task<IReadOnlyList<VendorProductListItem>> ListByStoreAsync(
        Guid storeId,
        string? status,
        int limit,
        DateTimeOffset? cursorCreatedAt,
        Guid? cursorId,
        CancellationToken cancellationToken);
}
