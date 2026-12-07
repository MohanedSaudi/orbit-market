using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Infrastructure.Persistence;

namespace Orbit.Modules.Ordering.Infrastructure.Checkout;

internal sealed class VendorStoreStatusRepository(OrderingDbContext dbContext) : IVendorStoreStatusRepository
{
    public Task<VendorStoreStatus?> GetByStoreIdAsync(Guid storeId, CancellationToken cancellationToken) =>
        dbContext.VendorStoreStatuses.FirstOrDefaultAsync(x => x.StoreId == storeId, cancellationToken);

    public async Task<IReadOnlyList<Guid>> GetSuspendedStoreIdsAsync(
        IReadOnlyCollection<Guid> storeIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(storeIds);

        if (storeIds.Count == 0)
        {
            return [];
        }

        return await dbContext.VendorStoreStatuses
            .AsNoTracking()
            .Where(x => storeIds.Contains(x.StoreId) && x.IsSuspended)
            .Select(x => x.StoreId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task AddAsync(VendorStoreStatus status, CancellationToken cancellationToken) =>
        await dbContext.VendorStoreStatuses.AddAsync(status, cancellationToken).ConfigureAwait(false);
}
