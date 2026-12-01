using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Application.StoreCopies;

internal interface IStoreSummaryReadRepository
{
    Task<StoreSummaryDto?> GetByIdAsync(Guid storeId, CancellationToken cancellationToken);
}
