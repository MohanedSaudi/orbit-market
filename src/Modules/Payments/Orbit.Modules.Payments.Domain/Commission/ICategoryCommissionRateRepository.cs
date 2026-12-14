namespace Orbit.Modules.Payments.Domain.Commission;

internal interface ICategoryCommissionRateRepository
{
    Task<CategoryCommissionRate?> GetByCategoryIdAsync(Guid categoryId, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, CategoryCommissionRate>> GetByCategoryIdsAsync(
        IReadOnlyCollection<Guid> categoryIds,
        CancellationToken cancellationToken);

    Task AddAsync(CategoryCommissionRate rate, CancellationToken cancellationToken);
}
