using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Domain.Wallet;

namespace Orbit.Modules.Ads.Application.IntegrationEventHandlers;

/// <summary>
/// Ads-owned consumer contract matching the <c>payments.ad-top-up-paid</c> integration event schema.
/// </summary>
internal sealed record AdTopUpPaidMessage(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid TopUpId,
    Guid StoreId,
    long AmountMinorUnits,
    string CurrencyCode,
    Guid PaymentIntentId);

internal sealed class OnAdTopUpPaidHandler(
    IAdWalletRepository walletRepository,
    TimeProvider timeProvider,
    ILogger<OnAdTopUpPaidHandler> logger)
    : IIntegrationEventHandler<AdTopUpPaidMessage>
{
    public const string EventType = "payments.ad-top-up-paid";

    public async Task HandleAsync(
        ConsumeContext<AdTopUpPaidMessage> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        AdTopUpPaidMessage message = context.Message;
        using Activity? activity = AdsTelemetry.ActivitySource.StartActivity("ads.wallet.on_ad_top_up_paid");
        activity?.SetTag("orbit.ads.event_id", context.EventId);
        activity?.SetTag("orbit.ads.store_id", message.StoreId);

        if (message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("AdTopUpPaid event contained an empty StoreId.");
        }

        if (message.AmountMinorUnits <= 0)
        {
            throw new NonRetryableIntegrationEventException("AdTopUpPaid event contained a non-positive amount.");
        }

        Result<Currency> currencyResult = Currency.FromCode(message.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"AdTopUpPaid event contained unsupported currency '{message.CurrencyCode}'.");
        }

        Money amount = Money.FromMinorUnits(message.AmountMinorUnits, currencyResult.Value).Value;
        AdWallet? wallet = await walletRepository
            .GetByStoreIdAsync(message.StoreId, cancellationToken)
            .ConfigureAwait(false);

        if (wallet is null)
        {
            Result<AdWallet> created = AdWallet.Create(message.StoreId, currencyResult.Value, null, timeProvider);
            if (created.IsFailure)
            {
                throw new NonRetryableIntegrationEventException(created.Error.Description);
            }

            wallet = created.Value;
            await walletRepository.AddAsync(wallet, cancellationToken).ConfigureAwait(false);
        }

        string reference = message.PaymentIntentId != Guid.Empty
            ? $"topup:{message.PaymentIntentId:N}"
            : $"topup:{message.TopUpId:N}";

        Result<WalletEntry> topUp = wallet.TopUp(amount, reference, WalletEntryKind.TopUp, timeProvider);
        if (topUp.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(topUp.Error.Description);
        }

        AdsTelemetry.WalletTopUpsCredited.Add(1, new KeyValuePair<string, object?>("currency", currencyResult.Value.Code));
        AdsTelemetry.WalletTopUpCredited(
            logger,
            wallet.Id.Value,
            message.StoreId,
            context.EventId,
            amount.MinorUnits,
            currencyResult.Value.Code);
    }
}
