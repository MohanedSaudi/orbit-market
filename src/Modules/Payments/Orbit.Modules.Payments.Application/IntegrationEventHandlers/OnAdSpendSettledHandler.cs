using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.Ledger;
using Orbit.Modules.Payments.Domain.Ledger;

namespace Orbit.Modules.Payments.Application.IntegrationEventHandlers;

/// <summary>
/// Recognizes batched click ad spend revenue by posting <c>Dr AdWalletLiability / Cr AdRevenue</c>
/// when Ads publishes <see cref="AdSpendSettledIntegrationEvent"/>.
/// </summary>
internal sealed class OnAdSpendSettledHandler(
    IAdLedgerAccountProvider accountProvider,
    IJournalEntryRepository journalEntryRepository,
    TimeProvider timeProvider,
    ILogger<OnAdSpendSettledHandler> logger) : IIntegrationEventHandler<AdSpendSettledIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<AdSpendSettledIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        AdSpendSettledIntegrationEvent message = context.Message;

        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.on_ad_spend_settled");
        activity?.SetTag("orbit.payments.event_id", context.EventId);
        activity?.SetTag("orbit.payments.settlement_batch_id", message.SettlementBatchId);
        activity?.SetTag("orbit.payments.campaign_id", message.CampaignId);
        activity?.SetTag("orbit.payments.store_id", message.StoreId);

        if (message.SettlementBatchId == Guid.Empty
            || message.CampaignId == Guid.Empty
            || message.StoreId == Guid.Empty
            || message.ClickCount < 0
            || message.TotalAmountMinorUnits <= 0)
        {
            throw new NonRetryableIntegrationEventException(
                "AdSpendSettled event has invalid identifiers, negative click count, or non-positive amount.");
        }

        Result<Currency> currencyResult = Currency.FromCode(message.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"AdSpendSettled event has invalid currency '{message.CurrencyCode}': {currencyResult.Error.Code}.");
        }

        string idempotencyKey = $"ad-spend-settled:{message.SettlementBatchId:N}";
        string referenceId = message.SettlementBatchId.ToString("D");
        if (await journalEntryRepository.GetByIdempotencyKeyAsync(idempotencyKey, cancellationToken).ConfigureAwait(false) is not null)
        {
            PaymentsApplicationTelemetry.AdLedgerOperations.Add(
                1,
                new KeyValuePair<string, object?>("operation", "ad_spend_settled"),
                new KeyValuePair<string, object?>("outcome", "already_posted"));
            PaymentsApplicationTelemetry.AdLedgerEventSkipped(logger, "AdSpendSettled", referenceId, idempotencyKey);
            return;
        }

        Money amount = Money.FromMinorUnits(message.TotalAmountMinorUnits, currencyResult.Value).Value;
        AdLedgerAccounts accounts = await accountProvider
            .GetAdAccountsAsync(message.StoreId, currencyResult.Value, cancellationToken)
            .ConfigureAwait(false);

        Result<JournalEntry> entryResult = JournalEntry.PostAdRevenueRecognition(
            "AdSpendSettled",
            referenceId,
            message.StoreId,
            accounts.AdWalletLiabilityId,
            accounts.AdRevenueId,
            amount,
            idempotencyKey,
            $"Batched ad spend settlement {referenceId} ({message.ClickCount} clicks) for campaign {message.CampaignId:D}",
            "Ad wallet debited for settled click batch",
            "Platform ad revenue from settled click batch",
            timeProvider);
        if (entryResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"Failed to build AdSpendSettled journal entry: {entryResult.Error.Code} ({entryResult.Error.Description}).");
        }

        await journalEntryRepository.AddAsync(entryResult.Value, cancellationToken).ConfigureAwait(false);

        PaymentsApplicationTelemetry.AdLedgerOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "ad_spend_settled"),
            new KeyValuePair<string, object?>("outcome", "posted"));
        PaymentsApplicationTelemetry.AdRevenueRecognized(
            logger,
            "AdSpendSettled",
            referenceId,
            message.StoreId,
            entryResult.Value.Id.Value,
            amount.MinorUnits,
            currencyResult.Value.Code);
    }
}
