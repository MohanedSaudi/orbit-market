namespace Orbit.Modules.Payments.Domain.PaymentIntents;

internal interface IPaymentIntentRepository
{
    Task<PaymentIntent?> GetByIdAsync(PaymentIntentId id, CancellationToken cancellationToken);

    Task<PaymentIntent?> GetByOrderGroupIdAsync(Guid orderGroupId, CancellationToken cancellationToken);

    Task<PaymentIntent?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken);

    Task AddAsync(PaymentIntent paymentIntent, CancellationToken cancellationToken);
}
