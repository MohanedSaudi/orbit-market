using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Domain.Disputes;

internal interface IChargebackRepository
{
    Task<Chargeback?> GetByIdAsync(ChargebackId id, CancellationToken cancellationToken);

    Task<Chargeback?> GetByProviderDisputeAsync(
        string providerName,
        string providerDisputeId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<Chargeback>> GetByPaymentIntentIdAsync(
        PaymentIntentId paymentIntentId,
        CancellationToken cancellationToken);

    Task AddAsync(Chargeback chargeback, CancellationToken cancellationToken);
}
