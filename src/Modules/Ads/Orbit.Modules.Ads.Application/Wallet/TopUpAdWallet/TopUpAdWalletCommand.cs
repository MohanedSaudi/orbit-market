using Orbit.BuildingBlocks.Application.Idempotency;
using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Ads.Application.Wallet.TopUpAdWallet;

internal sealed record TopUpAdWalletCommand(
    Guid StoreId,
    long AmountMinorUnits,
    string CurrencyCode,
    string PaymentMethod,
    string IdempotencyKey) : ICommand<TopUpAdWalletResult>, IIdempotentCommand
{
    public string IdempotencyScope => $"ads:wallet:topup:{StoreId:N}";
}

internal sealed record TopUpAdWalletResult(
    Guid TopUpId,
    Guid PaymentIntentId,
    long AmountMinorUnits,
    string CurrencyCode,
    string? ClientToken,
    string? RedirectUrl);
