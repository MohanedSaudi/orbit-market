using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Domain.Disputes;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.Disputes.SupportRefunds;

internal sealed class SupportRefundExecutor(
    IPaymentProviderGateway providerGateway,
    IDisputeLedgerAccountProvider disputeAccountProvider,
    IJournalEntryRepository journalEntryRepository,
    TimeProvider timeProvider,
    IPlatformLedgerAccountProvider? platformAccountProvider = null)
{
    public async Task<Result> ExecuteAsync(
        SupportRefundRequest request,
        PaymentIntent intent,
        Guid actorId,
        string actorRole,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(intent);

        if (request.Status != SupportRefundStatus.Approved)
        {
            return DisputeErrors.SupportRefundNotApproved;
        }

        if (intent.Status is PaymentStatus.Pending or PaymentStatus.Voided or PaymentStatus.Failed)
        {
            return DisputeErrors.PaymentNotCaptured;
        }

        Money refundAmount = request.RefundAmount;
        if (refundAmount.Currency != intent.Amount.Currency)
        {
            return DisputeErrors.CurrencyMismatch;
        }

        if (refundAmount.MinorUnits > intent.RemainingRefundableAmount.MinorUnits)
        {
            return PaymentErrors.RefundExceedsCapture;
        }

        if (intent.ProviderReference is null)
        {
            return Error.Conflict("Payments.MissingProviderReference", "Payment intent has no provider reference to refund.");
        }

        string idempotencyKey = $"support-refund:{request.Id.Value:N}";
        string prefix = request.FundingSource == SupportRefundFundingSource.PlatformGoodwillExpense
            ? "GoodwillRefund"
            : "SupportRefund";
        string refundReason = BuildReason(prefix, request.Id.Value, request.Reason);

        Result<ProviderOperationResult> providerResult = await providerGateway
            .RefundPaymentAsync(
                new ProviderRefundPaymentRequest(intent.Id, intent.ProviderReference, refundAmount, refundReason, idempotencyKey),
                cancellationToken)
            .ConfigureAwait(false);
        if (providerResult.IsFailure)
        {
            return providerResult.Error;
        }

        Result intentRefundResult = intent.Refund(
            refundAmount,
            refundReason,
            providerResult.Value.ProviderReference,
            timeProvider);
        if (intentRefundResult.IsFailure)
        {
            return intentRefundResult.Error;
        }

        DisputeLedgerAccounts accounts = await disputeAccountProvider
            .GetDisputeAccountsAsync(request.VendorId, refundAmount.Currency, cancellationToken)
            .ConfigureAwait(false);

        bool isSettled = await journalEntryRepository
            .GetByIdempotencyKeyAsync($"commission:{request.SubOrderId:N}", cancellationToken)
            .ConfigureAwait(false) is not null
            || await journalEntryRepository
                .GetByIdempotencyKeyAsync($"escrow-release:{request.SubOrderId:N}", cancellationToken)
                .ConfigureAwait(false) is not null;

        JournalLineInput debitLine;
        string journalIdempotencyKey;
        if (request.FundingSource == SupportRefundFundingSource.PlatformGoodwillExpense)
        {
            debitLine = JournalLineInput.Debit(accounts.GoodwillExpenseId, refundAmount, "Platform goodwill refund expense absorbed");
            journalIdempotencyKey = $"support-refund-goodwill:{request.OrderGroupId:N}:{request.SubOrderId:N}:{request.Id.Value:N}";
        }
        else if (!isSettled)
        {
            IPlatformLedgerAccountProvider escrowProvider = platformAccountProvider
                ?? disputeAccountProvider as IPlatformLedgerAccountProvider
                ?? throw new InvalidOperationException("IPlatformLedgerAccountProvider must be registered for pre-settlement support refunds.");
            PlatformLedgerAccounts platformAccounts = await escrowProvider
                .GetCaptureAndRefundAccountsAsync(refundAmount.Currency, cancellationToken)
                .ConfigureAwait(false);
            debitLine = JournalLineInput.Debit(platformAccounts.EscrowId, refundAmount, "Escrow liability debited for pre-settlement support refund");
            journalIdempotencyKey = $"support-refund-escrow:{request.SubOrderId:N}:{request.Id.Value:N}";
        }
        else
        {
            debitLine = JournalLineInput.Debit(accounts.VendorPayableId, refundAmount, "Vendor balance debited for support refund");
            journalIdempotencyKey = idempotencyKey;
        }

        JournalLineInput creditLine = JournalLineInput.Credit(
            accounts.PlatformCashId,
            refundAmount,
            request.FundingSource == SupportRefundFundingSource.PlatformGoodwillExpense
                ? "Gateway cash refunded to buyer (goodwill)"
                : "Gateway cash refunded to buyer (support)");

        Result<JournalEntry> entryResult = JournalEntry.Post(
            referenceType: prefix,
            referenceId: request.Id.Value.ToString("D"),
            idempotencyKey: journalIdempotencyKey,
            description: refundReason,
            lines: [debitLine, creditLine],
            timeProvider: timeProvider);
        if (entryResult.IsFailure)
        {
            return entryResult.Error;
        }

        JournalEntry entry = entryResult.Value;
        await journalEntryRepository.AddAsync(entry, cancellationToken).ConfigureAwait(false);

        return request.MarkExecuted(
            entry.Id,
            providerResult.Value.ProviderReference,
            actorId,
            actorRole,
            timeProvider);
    }

    private static string BuildReason(string prefix, Guid requestId, string reason)
    {
        string formatted = $"{prefix}:{requestId:D}: {reason.Trim()}";
        return formatted.Length <= PaymentIntent.MaxReasonLength
            ? formatted
            : formatted[..PaymentIntent.MaxReasonLength];
    }
}
