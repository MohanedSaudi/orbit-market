namespace Orbit.Modules.Catalog.Domain.StoreCopies;

internal interface IStoreSummaryRepository
{
    Task<StoreSummary?> GetByIdAsync(StoreSummaryId id, CancellationToken cancellationToken);

    Task AddAsync(StoreSummary summary, CancellationToken cancellationToken);
}
