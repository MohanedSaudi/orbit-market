using Orbit.BuildingBlocks.Application.Idempotency;
using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Ads.Application.Wallet.TransferFromSalesBalance;

internal sealed record TransferFromSalesBalanceCommand(
    Guid StoreId,
    long AmountMinorUnits,
    string CurrencyCode,
    string IdempotencyKey) : ICommand<TransferFromSalesBalanceResult>, IIdempotentCommand
{
    public string IdempotencyScope => $"ads:wallet:transfer:{StoreId:N}";
}

internal sealed record TransferFromSalesBalanceResult(
    Guid WalletId,
    Guid EntryId,
    long NewBalanceMinorUnits,
    string CurrencyCode,
    string Reference);
