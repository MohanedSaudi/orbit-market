using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Payments.Domain.Commission;
using Orbit.Modules.Payments.Infrastructure.Persistence;

namespace Orbit.Modules.Payments.Infrastructure.Commission;

internal sealed class VendorCommissionProfileRepository(PaymentsDbContext dbContext)
    : IVendorCommissionProfileRepository
{
    public Task<VendorCommissionProfile?> GetByVendorIdAsync(Guid vendorId, CancellationToken cancellationToken) =>
        dbContext.VendorCommissionProfiles
            .SingleOrDefaultAsync(x => x.VendorId == vendorId, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, VendorCommissionProfile>> GetByVendorIdsAsync(
        IReadOnlyCollection<Guid> vendorIds,
        CancellationToken cancellationToken)
    {
        if (vendorIds.Count == 0)
        {
            return new Dictionary<Guid, VendorCommissionProfile>();
        }

        List<VendorCommissionProfile> rows = await dbContext.VendorCommissionProfiles
            .AsNoTracking()
            .Where(x => vendorIds.Contains(x.VendorId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows.ToDictionary(static x => x.VendorId);
    }

    public Task AddAsync(VendorCommissionProfile profile, CancellationToken cancellationToken) =>
        dbContext.VendorCommissionProfiles.AddAsync(profile, cancellationToken).AsTask();
}
