using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Domain.Wallet;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Ads.Application.Wallet.TransferFromSalesBalance;

internal sealed class TransferFromSalesBalanceCommandHandler(
    IVendorsApi vendorsApi,
    ISalesBalanceTransferGateway transferGateway,
    IAdWalletRepository walletRepository,
    IAdsUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<TransferFromSalesBalanceCommandHandler> logger)
    : ICommandHandler<TransferFromSalesBalanceCommand, TransferFromSalesBalanceResult>
{
    public async Task<Result<TransferFromSalesBalanceResult>> HandleAsync(
        TransferFromSalesBalanceCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = AdsTelemetry.ActivitySource.StartActivity("ads.wallet.transfer_from_sales");
        activity?.SetTag("orbit.ads.store_id", request.StoreId);

        bool isActive = await vendorsApi.IsStoreActiveAsync(request.StoreId, cancellationToken).ConfigureAwait(false);
        if (!isActive)
        {
            return WalletErrors.StoreNotActive;
        }

        Result<Currency> currencyResult = Currency.FromCode(request.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return currencyResult.Error;
        }

        Result<Money> amountResult = Money.FromMinorUnits(request.AmountMinorUnits, currencyResult.Value);
        if (amountResult.IsFailure || amountResult.Value.MinorUnits <= 0)
        {
            return WalletErrors.NonPositiveAmount;
        }

        Result<SalesBalanceTransferResult> transfer = await transferGateway
            .TransferToAdWalletAsync(request.StoreId, amountResult.Value, request.IdempotencyKey.Trim(), cancellationToken)
            .ConfigureAwait(false);
        if (transfer.IsFailure)
        {
            return transfer.Error;
        }

        AdWallet? wallet = await walletRepository
            .GetByStoreIdAsync(request.StoreId, cancellationToken)
            .ConfigureAwait(false);

        if (wallet is null)
        {
            Result<AdWallet> created = AdWallet.Create(request.StoreId, currencyResult.Value, null, timeProvider);
            if (created.IsFailure)
            {
                return created.Error;
            }

            wallet = created.Value;
            await walletRepository.AddAsync(wallet, cancellationToken).ConfigureAwait(false);
        }

        Result<WalletEntry> entryResult = wallet.TopUp(
            amountResult.Value,
            transfer.Value.TransferReference,
            WalletEntryKind.SalesBalanceTransfer,
            timeProvider);
        if (entryResult.IsFailure)
        {
            return entryResult.Error;
        }

        Result flush = await unitOfWork.FlushChangesAsync(cancellationToken).ConfigureAwait(false);
        if (flush.IsFailure)
        {
            return flush.Error;
        }

        AdsTelemetry.WalletSalesTransfers.Add(1, new KeyValuePair<string, object?>("currency", currencyResult.Value.Code));
        AdsTelemetry.WalletSalesTransferCompleted(
            logger,
            wallet.Id.Value,
            request.StoreId,
            amountResult.Value.MinorUnits,
            currencyResult.Value.Code);

        return Result.Success(new TransferFromSalesBalanceResult(
            wallet.Id.Value,
            entryResult.Value.Id.Value,
            wallet.Balance.MinorUnits,
            wallet.Balance.Currency.Code,
            entryResult.Value.Reference));
    }
}
