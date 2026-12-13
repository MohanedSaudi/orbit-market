using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Payments.Domain.Disputes;
using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.Infrastructure.Persistence;

namespace Orbit.Modules.Payments.Infrastructure.Disputes;

internal sealed class ChargebackRepository(PaymentsDbContext dbContext) : IChargebackRepository
{
    public Task<Chargeback?> GetByIdAsync(ChargebackId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        return dbContext.Chargebacks
            .Include(c => c.Evidences)
            .SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
    }

    public Task<Chargeback?> GetByProviderDisputeAsync(
        string providerName,
        string providerDisputeId,
        CancellationToken cancellationToken)
    {
        string normalizedProvider = providerName.Trim().ToLowerInvariant();
        string normalizedDisputeId = providerDisputeId.Trim();

        return dbContext.Chargebacks
            .Include(c => c.Evidences)
            .SingleOrDefaultAsync(
                c => c.ProviderDisputeReference.ProviderName == normalizedProvider
                    && c.ProviderDisputeReference.TransactionId == normalizedDisputeId,
                cancellationToken);
    }

    public async Task<IReadOnlyList<Chargeback>> GetByPaymentIntentIdAsync(
        PaymentIntentId paymentIntentId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paymentIntentId);
        return await dbContext.Chargebacks
            .Where(c => c.PaymentIntentId == paymentIntentId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task AddAsync(Chargeback chargeback, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(chargeback);
        await dbContext.Chargebacks.AddAsync(chargeback, cancellationToken).ConfigureAwait(false);
    }
}
