using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Commission.ResolveCommissionRate;
using Orbit.Modules.Payments.Application.Ledger.GetTrialBalance;
using Orbit.Modules.Payments.Application.Ledger.GetVendorBalance;
using Orbit.Modules.Payments.Application.PaymentIntents.AuthorizePayment;
using Orbit.Modules.Payments.Application.PaymentIntents.CapturePayment;
using Orbit.Modules.Payments.Application.PaymentIntents.RefundPayment;
using Orbit.Modules.Payments.Application.PaymentIntents.VoidAuthorization;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.PublicApi;

internal sealed class PaymentsApi(
    IDispatcher dispatcher,
    IPaymentIntentRepository paymentIntentRepository,
    TimeProvider timeProvider) : IPaymentsApi
{
    public async Task<InitiatePaymentResultDto> InitiatePaymentAsync(
        InitiatePaymentRequestDto request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Result<InitiatePaymentResultDto> result = await dispatcher.SendAsync(
            new AuthorizePaymentCommand(
                request.OrderGroupId,
                request.BuyerId,
                request.AmountMinorUnits,
                request.CurrencyCode,
                request.PaymentMethod,
                request.IdempotencyKey,
                request.Purpose,
                request.StoreId),
            cancellationToken).ConfigureAwait(false);

        return result.IsSuccess
            ? result.Value
            : new InitiatePaymentResultDto(
                Succeeded: false,
                PaymentIntentId: null,
                CaptureMode: null,
                ClientToken: null,
                RedirectUrl: null,
                ErrorCode: result.Error.Code,
                ErrorDescription: result.Error.Description);
    }

    public async Task<PaymentOperationResultDto> CapturePaymentAsync(
        CapturePaymentRequestDto request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Result<PaymentOperationResultDto> result = await dispatcher.SendAsync(
            new CapturePaymentCommand(
                request.PaymentIntentId,
                request.AmountMinorUnits,
                request.CurrencyCode,
                request.IdempotencyKey),
            cancellationToken).ConfigureAwait(false);

        return ToOperationResult(result, request.PaymentIntentId);
    }

    public async Task<PaymentOperationResultDto> VoidAuthorizationAsync(
        VoidAuthorizationRequestDto request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Result<PaymentOperationResultDto> result = await dispatcher.SendAsync(
            new VoidAuthorizationCommand(
                request.PaymentIntentId,
                request.Reason,
                request.IdempotencyKey),
            cancellationToken).ConfigureAwait(false);

        return ToOperationResult(result, request.PaymentIntentId);
    }

    public async Task<PaymentOperationResultDto> RefundPaymentAsync(
        RefundPaymentRequestDto request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Result<PaymentOperationResultDto> result = await dispatcher.SendAsync(
            new RefundPaymentCommand(
                request.PaymentIntentId,
                request.AmountMinorUnits,
                request.CurrencyCode,
                request.Reason,
                request.IdempotencyKey),
            cancellationToken).ConfigureAwait(false);

        return ToOperationResult(result, request.PaymentIntentId);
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

    public async Task<VendorBalanceDto?> GetVendorBalanceAsync(
        Guid vendorId,
        string currencyCode,
        CancellationToken cancellationToken)
    {
        if (vendorId == Guid.Empty || string.IsNullOrWhiteSpace(currencyCode))
        {
            return null;
        }

        Result<VendorBalanceDto?> result = await dispatcher
            .SendAsync(new GetVendorBalanceQuery(vendorId, currencyCode.Trim()), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess ? result.Value : null;
    }

    public async Task<TrialBalanceDto> GetTrialBalanceAsync(
        DateTimeOffset asOfUtc,
        string currencyCode,
        CancellationToken cancellationToken)
    {
        DateTimeOffset effectiveAsOf = asOfUtc == default ? timeProvider.GetUtcNow() : asOfUtc.ToUniversalTime();
        string normalizedCurrency = string.IsNullOrWhiteSpace(currencyCode) ? "EGP" : currencyCode.Trim().ToUpperInvariant();

        Result<TrialBalanceDto> result = await dispatcher
            .SendAsync(new GetTrialBalanceQuery(effectiveAsOf, normalizedCurrency), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? result.Value
            : new TrialBalanceDto(effectiveAsOf, normalizedCurrency, 0, 0, []);
    }

    public async Task<ResolvedCommissionRateDto> ResolveCommissionRateAsync(
        ResolveCommissionRateRequestDto request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Result<ResolvedCommissionRateDto> result = await dispatcher
            .SendAsync(new ResolveCommissionRateQuery(request.VendorId, request.CategoryId), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? result.Value
            : throw new InvalidOperationException(
                $"Failed to resolve commission rate for vendor '{request.VendorId}' and category '{request.CategoryId}': {result.Error.Code} ({result.Error.Description}).");
    }

    public async Task<IReadOnlyList<ResolvedCommissionRateDto>> ResolveCommissionRatesAsync(
        IReadOnlyList<ResolveCommissionRateRequestDto> requests,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(requests);

        if (requests.Count == 0)
        {
            return [];
        }

        Result<IReadOnlyList<ResolvedCommissionRateDto>> result = await dispatcher
            .SendAsync(new ResolveCommissionRatesQuery(requests), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? result.Value
            : throw new InvalidOperationException(
                $"Failed to resolve batch commission rates: {result.Error.Code} ({result.Error.Description}).");
    }

    private static PaymentOperationResultDto ToOperationResult(
        Result<PaymentOperationResultDto> result,
        Guid paymentIntentId) =>
        result.IsSuccess
            ? result.Value
            : new PaymentOperationResultDto(
                Succeeded: false,
                PaymentIntentId: paymentIntentId == Guid.Empty ? null : paymentIntentId,
                Status: null,
                CapturedAmountMinorUnits: 0,
                RefundedAmountMinorUnits: 0,
                ErrorCode: result.Error.Code,
                ErrorDescription: result.Error.Description);
}
