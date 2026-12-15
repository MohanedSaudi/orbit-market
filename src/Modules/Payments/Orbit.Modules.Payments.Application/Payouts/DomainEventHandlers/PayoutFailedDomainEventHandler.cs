using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.Payouts;
using Orbit.Modules.Payments.Domain.Payouts.Events;

namespace Orbit.Modules.Payments.Application.Payouts.DomainEventHandlers;

/// <summary>
/// Handles <see cref="PayoutFailedDomainEvent"/> inside the same unit-of-work transaction by posting an immutable
/// mirror ledger reversal (<c>DR ProviderClearing / CR VendorPayable</c>) to restore the vendor's balance and
/// recording a Finance alert (the transactional outbox simultaneously emits <c>PayoutFailedIntegrationEvent</c>).
/// </summary>
internal sealed class PayoutFailedDomainEventHandler(
    IPayoutBatchRepository payoutBatchRepository,
    IJournalEntryRepository journalEntryRepository,
    TimeProvider timeProvider,
    ILogger<PayoutFailedDomainEventHandler> logger)
    : INotificationHandler<DomainEventNotification<PayoutFailedDomainEvent>>
{
    public async Task HandleAsync(
        DomainEventNotification<PayoutFailedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        PayoutFailedDomainEvent failed = notification.DomainEvent;

        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.payouts.restore_failed_balance");
        activity?.SetTag("orbit.payments.payout_batch.id", failed.PayoutBatchId.Value);
        activity?.SetTag("orbit.payments.payout_line.id", failed.PayoutLineId.Value);
        activity?.SetTag("orbit.payments.vendor_id", failed.VendorId);

        PayoutBatch? batch = await payoutBatchRepository
            .GetByIdAsync(failed.PayoutBatchId, cancellationToken)
            .ConfigureAwait(false);
        PayoutLine? line = batch?.Lines.FirstOrDefault(l => l.Id == failed.PayoutLineId);
        if (line is null)
        {
            return;
        }

        string originalKey = PayoutLedgerKeys.BuildPayoutJournalKey(line.LineIdempotencyKey);
        JournalEntry? originalEntry = await journalEntryRepository
            .GetByIdempotencyKeyAsync(originalKey, cancellationToken)
            .ConfigureAwait(false);
        if (originalEntry is null)
        {
            return;
        }

        string restoreKey = PayoutLedgerKeys.BuildPayoutRestoreJournalKey(line.LineIdempotencyKey);
        JournalEntry? existingReversal = await journalEntryRepository
            .GetByIdempotencyKeyAsync(restoreKey, cancellationToken)
            .ConfigureAwait(false);
        if (existingReversal is not null)
        {
            return;
        }

        if (await journalEntryRepository.ExistsReversalForAsync(originalEntry.Id, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        string reason = $"Restore vendor balance after payout failure: {failed.FailureReason}";
        if (reason.Length > JournalEntry.MaxDescriptionLength)
        {
            reason = reason[..JournalEntry.MaxDescriptionLength];
        }

        Result<JournalEntry> reversalResult = originalEntry.CreateReversal(restoreKey, reason, timeProvider);
        if (reversalResult.IsFailure)
        {
            throw new InvalidOperationException(
                $"Failed to restore vendor balance for payout line '{failed.PayoutLineId.Value}': "
                + $"{reversalResult.Error.Code} - {reversalResult.Error.Description}");
        }

        JournalEntry reversal = reversalResult.Value;
        await journalEntryRepository.AddAsync(reversal, cancellationToken).ConfigureAwait(false);

        PaymentsApplicationTelemetry.PayoutLinesProcessed.Add(
            1,
            new KeyValuePair<string, object?>("outcome", "restored"),
            new KeyValuePair<string, object?>("currency", failed.Amount.Currency.Code));
        PaymentsApplicationTelemetry.PayoutFailedBalanceRestored(
            logger,
            failed.PayoutBatchId.Value,
            failed.PayoutLineId.Value,
            failed.VendorId,
            reversal.Id.Value,
            failed.Amount.MinorUnits,
            failed.Amount.Currency.Code,
            failed.FailureReason);
    }
}
