using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.PublicApi;

internal sealed class PaymentsApi(
    IPaymentIntentRepository paymentIntentRepository,
    TimeProvider timeProvider) : IPaymentsApi
{
    public Task<InitiatePaymentResultDto> InitiatePaymentAsync(
        InitiatePaymentRequestDto request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        // Provider gateway initiation (Paymob ACL) lands in ORB-045.
        return Task.FromResult(new InitiatePaymentResultDto(
            Succeeded: false,
            PaymentIntentId: null,
            CaptureMode: null,
            ClientToken: null,
            RedirectUrl: null,
            ErrorCode: "Payments.NotImplemented",
            ErrorDescription: "Payment provider initiation is implemented in ORB-045."));
    }

    public async Task<PaymentIntentDto?> GetPaymentIntentAsync(
        Guid paymentIntentId,
        CancellationToken cancellationToken)
    {
        if (paymentIntentId == Guid.Empty)
        {
            return null;
        }

        PaymentIntent? intent = await paymentIntentRepository
            .GetByIdAsync(PaymentIntentId.From(paymentIntentId), cancellationToken)
            .ConfigureAwait(false);

        if (intent is null)
        {
            return null;
        }

        return new PaymentIntentDto(
            intent.Id.Value,
            intent.OrderGroupId,
            intent.BuyerId,
            intent.Amount.MinorUnits,
            intent.AuthorizedAmount.MinorUnits,
            intent.CapturedAmount.MinorUnits,
            intent.RefundedAmount.MinorUnits,
            intent.Amount.Currency.Code,
            intent.Status.ToString(),
            intent.CaptureMode.ToString(),
            intent.PaymentMethod.ToString(),
            intent.ProviderReference?.ProviderName,
            intent.ProviderReference?.TransactionId,
            intent.CreatedAt,
            intent.UpdatedAt);
    }

    public Task<VendorBalanceDto?> GetVendorBalanceAsync(
        Guid vendorId,
        string currencyCode,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<VendorBalanceDto?>(null);
    }

    public Task<TrialBalanceDto> GetTrialBalanceAsync(
        DateTimeOffset asOfUtc,
        string currencyCode,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DateTimeOffset effectiveAsOf = asOfUtc == default ? timeProvider.GetUtcNow() : asOfUtc.ToUniversalTime();
        return Task.FromResult(new TrialBalanceDto(
            effectiveAsOf,
            string.IsNullOrWhiteSpace(currencyCode) ? "EGP" : currencyCode.Trim().ToUpperInvariant(),
            0,
            0,
            []));
    }
}
