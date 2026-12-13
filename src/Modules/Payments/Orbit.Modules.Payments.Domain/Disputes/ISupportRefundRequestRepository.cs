namespace Orbit.Modules.Payments.Domain.Disputes;

internal interface ISupportRefundRequestRepository
{
    Task<SupportRefundRequest?> GetByIdAsync(
        SupportRefundRequestId id,
        CancellationToken cancellationToken);

    Task AddAsync(SupportRefundRequest request, CancellationToken cancellationToken);
}
