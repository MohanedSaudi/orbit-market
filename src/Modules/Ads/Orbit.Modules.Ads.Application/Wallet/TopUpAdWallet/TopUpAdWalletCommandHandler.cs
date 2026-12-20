using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Domain.Wallet;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Ads.Application.Wallet.TopUpAdWallet;

internal sealed class TopUpAdWalletCommandHandler(
    IVendorsApi vendorsApi,
    IAdTopUpPaymentGateway paymentGateway,
    TimeProvider timeProvider,
    ILogger<TopUpAdWalletCommandHandler> logger)
    : ICommandHandler<TopUpAdWalletCommand, TopUpAdWalletResult>
{
    public async Task<Result<TopUpAdWalletResult>> HandleAsync(
        TopUpAdWalletCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = AdsTelemetry.ActivitySource.StartActivity("ads.wallet.top_up");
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

        Guid topUpId = Guid.CreateVersion7(timeProvider.GetUtcNow());
        Result<AdTopUpInitiationResult> initiation = await paymentGateway
            .InitiateTopUpAsync(
                topUpId,
                request.StoreId,
                amountResult.Value,
                request.PaymentMethod.Trim(),
                request.IdempotencyKey.Trim(),
                cancellationToken)
            .ConfigureAwait(false);

        if (initiation.IsFailure)
        {
            return initiation.Error;
        }

        AdsTelemetry.WalletTopUpsInitiated.Add(1, new KeyValuePair<string, object?>("currency", currencyResult.Value.Code));
        AdsTelemetry.WalletTopUpInitiated(
            logger,
            initiation.Value.TopUpId,
            request.StoreId,
            amountResult.Value.MinorUnits,
            currencyResult.Value.Code,
            initiation.Value.PaymentIntentId);

        return Result.Success(new TopUpAdWalletResult(
            initiation.Value.TopUpId,
            initiation.Value.PaymentIntentId,
            amountResult.Value.MinorUnits,
            currencyResult.Value.Code,
            initiation.Value.ClientToken,
            initiation.Value.RedirectUrl));
    }
}
