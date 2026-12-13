using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Payments.Domain.Disputes;
using Orbit.Modules.Payments.Infrastructure.Persistence;

namespace Orbit.Modules.Payments.Infrastructure.Disputes;

internal sealed class SupportRefundRequestRepository(PaymentsDbContext dbContext)
    : ISupportRefundRequestRepository
{
    public Task<SupportRefundRequest?> GetByIdAsync(
        SupportRefundRequestId id,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        return dbContext.SupportRefundRequests
            .Include(r => r.AuditEntries)
            .SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
    }

    public async Task AddAsync(SupportRefundRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await dbContext.SupportRefundRequests.AddAsync(request, cancellationToken).ConfigureAwait(false);
    }
}
