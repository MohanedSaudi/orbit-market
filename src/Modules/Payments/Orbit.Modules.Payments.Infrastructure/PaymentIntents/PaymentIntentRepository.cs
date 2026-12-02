using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.Infrastructure.Persistence;

namespace Orbit.Modules.Payments.Infrastructure.PaymentIntents;

internal sealed class PaymentIntentRepository(PaymentsDbContext dbContext) : IPaymentIntentRepository
{
    public Task<PaymentIntent?> GetByIdAsync(PaymentIntentId id, CancellationToken cancellationToken) =>
        dbContext.PaymentIntents.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<PaymentIntent?> GetByOrderGroupIdAsync(Guid orderGroupId, CancellationToken cancellationToken) =>
        dbContext.PaymentIntents.FirstOrDefaultAsync(x => x.OrderGroupId == orderGroupId, cancellationToken);

    public Task<PaymentIntent?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
        dbContext.PaymentIntents.FirstOrDefaultAsync(x => x.IdempotencyKey == idempotencyKey, cancellationToken);

    public async Task AddAsync(PaymentIntent paymentIntent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paymentIntent);
        await dbContext.PaymentIntents.AddAsync(paymentIntent, cancellationToken).ConfigureAwait(false);
    }
}
