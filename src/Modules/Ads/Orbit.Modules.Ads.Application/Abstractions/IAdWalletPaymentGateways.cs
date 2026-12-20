using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Application.Abstractions;

internal sealed record AdTopUpInitiationResult(
    Guid TopUpId,
    Guid PaymentIntentId,
    string? ClientToken,
    string? RedirectUrl);

internal interface IAdTopUpPaymentGateway
{
    Task<Result<AdTopUpInitiationResult>> InitiateTopUpAsync(
        Guid topUpId,
        Guid storeId,
        Money amount,
        string paymentMethod,
        string idempotencyKey,
        CancellationToken cancellationToken);
}

internal sealed record SalesBalanceTransferResult(string TransferReference);

internal interface ISalesBalanceTransferGateway
{
    Task<Result<SalesBalanceTransferResult>> TransferToAdWalletAsync(
        Guid storeId,
        Money amount,
        string idempotencyKey,
        CancellationToken cancellationToken);
}
