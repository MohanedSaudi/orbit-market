using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.Modules.Payments.Contracts;

public interface IPaymentsApi
{
    Task<InitiatePaymentResultDto> InitiatePaymentAsync(
        InitiatePaymentRequestDto request,
        CancellationToken cancellationToken);

    Task<PaymentOperationResultDto> CapturePaymentAsync(
        CapturePaymentRequestDto request,
        CancellationToken cancellationToken);

    Task<PaymentOperationResultDto> VoidAuthorizationAsync(
        VoidAuthorizationRequestDto request,
        CancellationToken cancellationToken);

    Task<PaymentOperationResultDto> RefundPaymentAsync(
        RefundPaymentRequestDto request,
        CancellationToken cancellationToken);

    Task<PaymentIntentDto?> GetPaymentIntentAsync(
        Guid paymentIntentId,
        CancellationToken cancellationToken);

    Task<VendorBalanceDto?> GetVendorBalanceAsync(
        Guid vendorId,
        string currencyCode,
        CancellationToken cancellationToken);

    Task<TrialBalanceDto> GetTrialBalanceAsync(
        DateTimeOffset asOfUtc,
        string currencyCode,
        CancellationToken cancellationToken);
}
