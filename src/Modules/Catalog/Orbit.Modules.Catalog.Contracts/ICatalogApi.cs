using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Contracts;

public interface ICatalogApi
{
    Task<ProductSummaryDto?> GetProductAsync(Guid productId, CancellationToken cancellationToken);

    Task<VariantSummaryDto?> GetVariantAsync(Guid variantId, CancellationToken cancellationToken);

    Task<IReadOnlyList<VariantSummaryDto>> GetVariantsByIdsAsync(
        IReadOnlyCollection<Guid> variantIds,
        CancellationToken cancellationToken);

    Task<CategoryDto?> GetCategoryAsync(Guid categoryId, CancellationToken cancellationToken);
}
