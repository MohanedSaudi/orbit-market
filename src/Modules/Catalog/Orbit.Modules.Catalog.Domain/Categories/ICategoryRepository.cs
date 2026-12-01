namespace Orbit.Modules.Catalog.Domain.Categories;

internal interface ICategoryRepository
{
    Task<Category?> GetByIdAsync(CategoryId id, CancellationToken cancellationToken);

    Task<bool> SlugExistsAsync(string slug, CategoryId? excludingId, CancellationToken cancellationToken);

    Task AddAsync(Category category, CancellationToken cancellationToken);
}
