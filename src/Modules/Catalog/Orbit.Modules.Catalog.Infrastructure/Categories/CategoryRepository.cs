using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Catalog.Domain.Categories;
using Orbit.Modules.Catalog.Infrastructure.Persistence;

namespace Orbit.Modules.Catalog.Infrastructure.Categories;

internal sealed class CategoryRepository(CatalogDbContext dbContext) : ICategoryRepository
{
    public Task<Category?> GetByIdAsync(CategoryId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        return dbContext.Categories.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public Task<bool> SlugExistsAsync(string slug, CategoryId? excludingId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);

        return excludingId is null
            ? dbContext.Categories.AnyAsync(x => x.Slug == slug, cancellationToken)
            : dbContext.Categories.AnyAsync(x => x.Slug == slug && x.Id != excludingId, cancellationToken);
    }

    public async Task AddAsync(Category category, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(category);
        await dbContext.Categories.AddAsync(category, cancellationToken).ConfigureAwait(false);
    }
}
