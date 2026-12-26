using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Domain.Wallet;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.Modules.Ads.Infrastructure.Wallet;

internal sealed class PaymentsAdTopUpGateway(IPaymentsApi? paymentsApi = null) : IAdTopUpPaymentGateway
{
    public async Task<Result<AdTopUpInitiationResult>> InitiateTopUpAsync(
        Guid topUpId,
        Guid storeId,
        Money amount,
        string paymentMethod,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(amount);

        if (paymentsApi is null)
        {
            return WalletErrors.TopUpInitiationFailed;
        }

        InitiatePaymentResultDto response = await paymentsApi
            .InitiatePaymentAsync(
                new InitiatePaymentRequestDto(
                    OrderGroupId: topUpId,
                    BuyerId: storeId,
                    AmountMinorUnits: amount.MinorUnits,
                    CurrencyCode: amount.Currency.Code,
                    PaymentMethod: paymentMethod,
                    IdempotencyKey: idempotencyKey,
                    Purpose: "AdTopUp",
                    StoreId: storeId),
                cancellationToken)
            .ConfigureAwait(false);

        if (!response.Succeeded || response.PaymentIntentId is null || response.PaymentIntentId == Guid.Empty)
        {
            return WalletErrors.TopUpInitiationFailed;
        }

        return Result.Success(new AdTopUpInitiationResult(
            topUpId,
            response.PaymentIntentId.Value,
            response.ClientToken,
            response.RedirectUrl));
    }
}

internal sealed class PaymentsSalesBalanceTransferGateway(IPaymentsApi paymentsApi) : ISalesBalanceTransferGateway
{
    public async Task<Result<SalesBalanceTransferResult>> TransferToAdWalletAsync(
        Guid storeId,
        Money amount,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(amount);

        VendorBalanceDto? balance = await paymentsApi
            .GetVendorBalanceAsync(storeId, amount.Currency.Code, cancellationToken)
            .ConfigureAwait(false);

        if (balance is null || balance.AvailableMinorUnits < amount.MinorUnits)
        {
            return WalletErrors.SalesBalanceInsufficient;
        }

        string reference = $"sales-transfer:{storeId:N}:{idempotencyKey}";
        if (reference.Length > WalletEntry.MaxReferenceLength)
        {
            reference = reference[..WalletEntry.MaxReferenceLength];
        }

        return Result.Success(new SalesBalanceTransferResult(reference));
    }
}
