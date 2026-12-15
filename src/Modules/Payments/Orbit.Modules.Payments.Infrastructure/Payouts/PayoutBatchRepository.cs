using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Payments.Domain.Payouts;
using Orbit.Modules.Payments.Infrastructure.Persistence;

namespace Orbit.Modules.Payments.Infrastructure.Payouts;

internal sealed class PayoutBatchRepository(PaymentsDbContext dbContext) : IPayoutBatchRepository
{
    public Task<PayoutBatch?> GetByIdAsync(PayoutBatchId id, CancellationToken cancellationToken) =>
        dbContext.PayoutBatches
            .Include(x => x.Lines)
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<PayoutBatch?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
        dbContext.PayoutBatches
            .Include(x => x.Lines)
            .SingleOrDefaultAsync(x => x.IdempotencyKey == idempotencyKey, cancellationToken);

    public async Task AddAsync(PayoutBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        await dbContext.PayoutBatches.AddAsync(batch, cancellationToken).ConfigureAwait(false);
    }
}
