using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Vendors.Domain.Applications;
using Orbit.Modules.Vendors.Domain.Stores;
using Orbit.Modules.Vendors.Infrastructure.Persistence;

namespace Orbit.Modules.Vendors.Infrastructure.Stores;

internal sealed class StoreRepository(VendorsDbContext dbContext) : IStoreRepository
{
    public Task<Store?> GetByIdAsync(StoreId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        return dbContext.Stores
            .Include("_members")
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public Task<Store?> GetByApplicationIdAsync(VendorApplicationId applicationId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(applicationId);
        return dbContext.Stores
            .Include("_members")
            .SingleOrDefaultAsync(x => x.ApplicationId == applicationId, cancellationToken);
    }

    public async Task AddAsync(Store store, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        await dbContext.Stores.AddAsync(store, cancellationToken).ConfigureAwait(false);
    }
}
