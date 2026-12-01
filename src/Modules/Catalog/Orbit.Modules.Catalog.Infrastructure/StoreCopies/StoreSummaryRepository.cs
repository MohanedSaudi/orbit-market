using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Catalog.Domain.StoreCopies;
using Orbit.Modules.Catalog.Infrastructure.Persistence;

namespace Orbit.Modules.Catalog.Infrastructure.StoreCopies;

internal sealed class StoreSummaryRepository(CatalogDbContext dbContext) : IStoreSummaryRepository
{
    public Task<StoreSummary?> GetByIdAsync(StoreSummaryId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        return dbContext.StoreSummaries.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public async Task AddAsync(StoreSummary summary, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(summary);
        await dbContext.StoreSummaries.AddAsync(summary, cancellationToken).ConfigureAwait(false);
    }
}
