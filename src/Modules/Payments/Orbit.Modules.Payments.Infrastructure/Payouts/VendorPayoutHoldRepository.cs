using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Payments.Domain.Payouts;
using Orbit.Modules.Payments.Infrastructure.Persistence;

namespace Orbit.Modules.Payments.Infrastructure.Payouts;

internal sealed class VendorPayoutHoldRepository(PaymentsDbContext dbContext) : IVendorPayoutHoldRepository
{
    public Task<VendorPayoutHold?> GetByVendorIdAsync(Guid vendorId, CancellationToken cancellationToken) =>
        dbContext.VendorPayoutHolds.FirstOrDefaultAsync(x => x.VendorId == vendorId, cancellationToken);

    public Task<bool> IsPayoutHeldAsync(Guid vendorId, CancellationToken cancellationToken) =>
        dbContext.VendorPayoutHolds
            .AsNoTracking()
            .AnyAsync(x => x.VendorId == vendorId && x.IsHeld, cancellationToken);

    public async Task AddAsync(VendorPayoutHold hold, CancellationToken cancellationToken) =>
        await dbContext.VendorPayoutHolds.AddAsync(hold, cancellationToken).ConfigureAwait(false);
}
