using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Catalog.Domain.Products;
using Orbit.Modules.Catalog.Infrastructure.Persistence;

namespace Orbit.Modules.Catalog.Infrastructure.Products;

internal sealed class ProductRepository(CatalogDbContext dbContext) : IProductRepository
{
    public Task<Product?> GetByIdAsync(ProductId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        return dbContext.Products
            .Include("_variants")
            .Include("_media")
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public Task<bool> SlugExistsForStoreAsync(
        Guid storeId,
        string slug,
        ProductId? excludingId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);

        return excludingId is null
            ? dbContext.Products.AnyAsync(x => x.StoreId == storeId && x.Slug == slug, cancellationToken)
            : dbContext.Products.AnyAsync(
                x => x.StoreId == storeId && x.Slug == slug && x.Id != excludingId,
                cancellationToken);
    }

    public async Task AddAsync(Product product, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(product);
        await dbContext.Products.AddAsync(product, cancellationToken).ConfigureAwait(false);
    }
}
