namespace Orbit.Modules.Payments.Domain.Payouts;

internal interface IPayoutBatchRepository
{
    Task<PayoutBatch?> GetByIdAsync(PayoutBatchId id, CancellationToken cancellationToken);

    Task<PayoutBatch?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken);

    Task AddAsync(PayoutBatch batch, CancellationToken cancellationToken);
}
