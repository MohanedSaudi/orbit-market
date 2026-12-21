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
/// Recognizes fixed placement revenue by posting <c>Dr AdWalletLiability / Cr AdRevenue</c>
/// when Ads publishes <see cref="PlacementBookedIntegrationEvent"/>.
/// </summary>
internal sealed class OnPlacementBookedHandler(
    IAdLedgerAccountProvider accountProvider,
    IJournalEntryRepository journalEntryRepository,
    TimeProvider timeProvider,
    ILogger<OnPlacementBookedHandler> logger) : IIntegrationEventHandler<PlacementBookedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<PlacementBookedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        PlacementBookedIntegrationEvent message = context.Message;

        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.on_placement_booked");
        activity?.SetTag("orbit.payments.event_id", context.EventId);
        activity?.SetTag("orbit.payments.booking_id", message.BookingId);
        activity?.SetTag("orbit.payments.store_id", message.StoreId);

        if (message.BookingId == Guid.Empty || message.StoreId == Guid.Empty || message.TotalFeeMinorUnits <= 0)
        {
            throw new NonRetryableIntegrationEventException("PlacementBooked event has invalid identifiers or non-positive fee.");
        }

        Result<Currency> currencyResult = Currency.FromCode(message.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"PlacementBooked event has invalid currency '{message.CurrencyCode}': {currencyResult.Error.Code}.");
        }

        string idempotencyKey = $"placement-booked:{message.BookingId:N}";
        string referenceId = message.BookingId.ToString("D");
        if (await journalEntryRepository.GetByIdempotencyKeyAsync(idempotencyKey, cancellationToken).ConfigureAwait(false) is not null)
        {
            PaymentsApplicationTelemetry.AdLedgerOperations.Add(
                1,
                new KeyValuePair<string, object?>("operation", "placement_booked"),
                new KeyValuePair<string, object?>("outcome", "already_posted"));
            PaymentsApplicationTelemetry.AdLedgerEventSkipped(logger, "PlacementBooked", referenceId, idempotencyKey);
            return;
        }

        Money amount = Money.FromMinorUnits(message.TotalFeeMinorUnits, currencyResult.Value).Value;
        AdLedgerAccounts accounts = await accountProvider
            .GetAdAccountsAsync(message.StoreId, currencyResult.Value, cancellationToken)
            .ConfigureAwait(false);

        Result<JournalEntry> entryResult = JournalEntry.PostAdRevenueRecognition(
            "PlacementBooked",
            referenceId,
            message.StoreId,
            accounts.AdWalletLiabilityId,
            accounts.AdRevenueId,
            amount,
            idempotencyKey,
            $"Placement booking {referenceId} for store {message.StoreId:D}",
            "Ad wallet debited for placement booking",
            "Platform ad revenue from placement booking",
            timeProvider);
        if (entryResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"Failed to build PlacementBooked journal entry: {entryResult.Error.Code} ({entryResult.Error.Description}).");
        }

        await journalEntryRepository.AddAsync(entryResult.Value, cancellationToken).ConfigureAwait(false);

        PaymentsApplicationTelemetry.AdLedgerOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "placement_booked"),
            new KeyValuePair<string, object?>("outcome", "posted"));
        PaymentsApplicationTelemetry.AdRevenueRecognized(
            logger,
            "PlacementBooked",
            referenceId,
            message.StoreId,
            entryResult.Value.Id.Value,
            amount.MinorUnits,
            currencyResult.Value.Code);
    }
}
