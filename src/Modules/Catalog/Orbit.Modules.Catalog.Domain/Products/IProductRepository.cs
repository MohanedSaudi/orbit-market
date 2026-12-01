namespace Orbit.Modules.Catalog.Domain.Products;

internal interface IProductRepository
{
    Task<Product?> GetByIdAsync(ProductId id, CancellationToken cancellationToken);

    Task<bool> SlugExistsForStoreAsync(Guid storeId, string slug, ProductId? excludingId, CancellationToken cancellationToken);

    Task AddAsync(Product product, CancellationToken cancellationToken);
}
