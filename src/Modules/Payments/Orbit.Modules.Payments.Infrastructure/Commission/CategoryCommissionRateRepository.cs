using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Payments.Domain.Commission;
using Orbit.Modules.Payments.Infrastructure.Persistence;

namespace Orbit.Modules.Payments.Infrastructure.Commission;

internal sealed class CategoryCommissionRateRepository(PaymentsDbContext dbContext)
    : ICategoryCommissionRateRepository
{
    public Task<CategoryCommissionRate?> GetByCategoryIdAsync(Guid categoryId, CancellationToken cancellationToken) =>
        dbContext.CategoryCommissionRates
            .SingleOrDefaultAsync(x => x.CategoryId == categoryId, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, CategoryCommissionRate>> GetByCategoryIdsAsync(
        IReadOnlyCollection<Guid> categoryIds,
        CancellationToken cancellationToken)
    {
        if (categoryIds.Count == 0)
        {
            return new Dictionary<Guid, CategoryCommissionRate>();
        }

        List<CategoryCommissionRate> rows = await dbContext.CategoryCommissionRates
            .AsNoTracking()
            .Where(x => categoryIds.Contains(x.CategoryId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows.ToDictionary(static x => x.CategoryId);
    }

    public Task AddAsync(CategoryCommissionRate rate, CancellationToken cancellationToken) =>
        dbContext.CategoryCommissionRates.AddAsync(rate, cancellationToken).AsTask();
}
