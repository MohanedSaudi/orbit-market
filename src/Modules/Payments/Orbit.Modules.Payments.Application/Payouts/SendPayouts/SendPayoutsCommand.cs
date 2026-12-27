using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.Ledger;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.Payouts;

namespace Orbit.Modules.Payments.Application.Payouts.SendPayouts;

internal sealed record SendPayoutsCommand(Guid PayoutBatchId) : ICommand<SendPayoutsResponse>;

internal sealed record SendPayoutsResponse(
    PayoutBatchDto Batch,
    int SentCount,
    int FailedCount,
    bool AlreadyProcessed);

internal sealed class SendPayoutsCommandValidator : AbstractValidator<SendPayoutsCommand>
{
    public SendPayoutsCommandValidator()
    {
        RuleFor(x => x.PayoutBatchId).NotEmpty();
    }
}

internal sealed class SendPayoutsCommandHandler(
    IPayoutBatchRepository payoutBatchRepository,
    IBankAccountRepository bankAccountRepository,
    IPayoutLedgerAccountProvider ledgerAccountProvider,
    IJournalEntryRepository journalEntryRepository,
    IBankTransferGateway bankTransferGateway,
    TimeProvider timeProvider,
    ILogger<SendPayoutsCommandHandler> logger,
    ILedgerReadRepository? ledgerReadRepository = null,
    IPayoutBatchReadRepository? payoutBatchReadRepository = null)
    : ICommandHandler<SendPayoutsCommand, SendPayoutsResponse>
{
    public async Task<Result<SendPayoutsResponse>> HandleAsync(
        SendPayoutsCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.payouts.send_batch");
        activity?.SetTag("orbit.payments.payout_batch.id", request.PayoutBatchId);

        PayoutBatch? batch = await payoutBatchRepository
            .GetByIdAsync(PayoutBatchId.From(request.PayoutBatchId), cancellationToken)
            .ConfigureAwait(false);
        if (batch is null)
        {
            return PayoutErrors.BatchNotFound;
        }

        if (batch.Status is PayoutBatchStatus.Completed or PayoutBatchStatus.PartiallyFailed or PayoutBatchStatus.Failed)
        {
            int existingSent = batch.Lines.Count(l => l.Status == PayoutLineStatus.Sent);
            int existingFailed = batch.Lines.Count(l => l.Status == PayoutLineStatus.Failed);
            activity?.SetTag("orbit.payments.payout_batch.already_processed", true);
            PaymentsApplicationTelemetry.PayoutBatchOperations.Add(
                1,
                new KeyValuePair<string, object?>("operation", "send"),
                new KeyValuePair<string, object?>("outcome", "already_processed"));
            return Result.Success(new SendPayoutsResponse(
                PayoutBatchMapper.ToDto(batch),
                existingSent,
                existingFailed,
                AlreadyProcessed: true));
        }

        if (batch.Status == PayoutBatchStatus.Approved)
        {
            Result beginResult = batch.BeginSending(timeProvider);
            if (beginResult.IsFailure)
            {
                return beginResult.Error;
            }
        }
        else if (batch.Status != PayoutBatchStatus.Sending)
        {
            return PayoutErrors.InvalidStatusTransition;
        }

        List<PayoutLine> pendingLines = batch.Lines
            .Where(l => l.Status == PayoutLineStatus.Pending)
            .ToList();

        List<Guid> pendingVendorIds = pendingLines.Select(l => l.VendorId).Distinct().ToList();
        IReadOnlyDictionary<Guid, BankAccount> bankAccounts = await bankAccountRepository
            .GetByVendorIdsAsync(pendingVendorIds, cancellationToken)
            .ConfigureAwait(false);

        Dictionary<Guid, long> reservedByOtherBatches = await LoadReservedByOtherOpenBatchesAsync(
            batch.Id.Value,
            batch.Currency.Code,
            cancellationToken).ConfigureAwait(false);

        List<BankTransferLineRequest> transferRequests = [];
        Dictionary<PayoutLineId, JournalEntryId> payoutEntriesByLine = [];

        foreach (PayoutLine line in pendingLines)
        {
            string? insufficientBalanceReason = await CheckUnreservedBalanceAsync(
                line,
                reservedByOtherBatches,
                cancellationToken).ConfigureAwait(false);
            if (insufficientBalanceReason is not null)
            {
                Result failResult = batch.MarkLineFailed(line.Id, insufficientBalanceReason, timeProvider);
                if (failResult.IsFailure)
                {
                    return failResult.Error;
                }

                continue;
            }

            Result<JournalEntryId> ledgerResult = await EnsureVendorPayoutEntryAsync(batch, line, cancellationToken)
                .ConfigureAwait(false);
            if (ledgerResult.IsFailure)
            {
                return ledgerResult.Error;
            }

            payoutEntriesByLine[line.Id] = ledgerResult.Value;

            if (!bankAccounts.TryGetValue(line.VendorId, out BankAccount? account) || account.Id != line.BankAccountId)
            {
                Result failResult = batch.MarkLineFailed(
                    line.Id,
                    "Vendor payout bank account changed or was removed before bank dispatch.",
                    timeProvider);
                if (failResult.IsFailure)
                {
                    return failResult.Error;
                }

                continue;
            }

            transferRequests.Add(new BankTransferLineRequest(
                line.Id,
                line.VendorId,
                line.LineIdempotencyKey,
                line.Amount,
                account.AccountHolderName,
                account.BankName,
                account.Iban,
                account.SwiftBic));
        }

        if (transferRequests.Count > 0)
        {
            Result<BankTransferBatchResult> gatewayResult = await bankTransferGateway
                .DispatchBatchAsync(
                    new BankTransferBatchRequest(batch.Id, batch.IdempotencyKey, batch.Currency, transferRequests),
                    cancellationToken)
                .ConfigureAwait(false);

            if (gatewayResult.IsFailure)
            {
                activity?.SetStatus(ActivityStatusCode.Error, gatewayResult.Error.Code);
                PaymentsApplicationTelemetry.PayoutBatchOperations.Add(
                    1,
                    new KeyValuePair<string, object?>("operation", "send"),
                    new KeyValuePair<string, object?>("outcome", "gateway_error"));
                return gatewayResult.Error;
            }

            Dictionary<PayoutLineId, BankTransferLineResult> resultsByLine = gatewayResult.Value.LineResults
                .ToDictionary(r => r.LineId);

            foreach (BankTransferLineRequest transfer in transferRequests)
            {
                if (resultsByLine.TryGetValue(transfer.LineId, out BankTransferLineResult? lineResult)
                    && lineResult.Accepted
                    && !string.IsNullOrWhiteSpace(lineResult.BankTransferReference))
                {
                    Result markSent = batch.MarkLineSent(
                        transfer.LineId,
                        lineResult.BankTransferReference,
                        payoutEntriesByLine[transfer.LineId],
                        timeProvider);
                    if (markSent.IsFailure)
                    {
                        return markSent.Error;
                    }
                }
                else
                {
                    string reason = string.IsNullOrWhiteSpace(lineResult?.FailureReason)
                        ? "Bank transfer gateway rejected payout line."
                        : lineResult.FailureReason;
                    Result markFailed = batch.MarkLineFailed(transfer.LineId, reason, timeProvider);
                    if (markFailed.IsFailure)
                    {
                        return markFailed.Error;
                    }
                }
            }
        }

        int sentCount = batch.Lines.Count(l => l.Status == PayoutLineStatus.Sent);
        int failedCount = batch.Lines.Count(l => l.Status == PayoutLineStatus.Failed);

        PaymentsApplicationTelemetry.PayoutBatchOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "send"),
            new KeyValuePair<string, object?>("outcome", batch.Status.ToString()));
        if (sentCount > 0)
        {
            PaymentsApplicationTelemetry.PayoutLinesProcessed.Add(
                sentCount,
                new KeyValuePair<string, object?>("outcome", "sent"),
                new KeyValuePair<string, object?>("currency", batch.Currency.Code));
        }

        if (failedCount > 0)
        {
            PaymentsApplicationTelemetry.PayoutLinesProcessed.Add(
                failedCount,
                new KeyValuePair<string, object?>("outcome", "failed"),
                new KeyValuePair<string, object?>("currency", batch.Currency.Code));
        }

        PaymentsApplicationTelemetry.PayoutBatchDispatched(
            logger,
            batch.Id.Value,
            batch.IdempotencyKey,
            bankTransferGateway.ProviderName,
            batch.Status,
            sentCount,
            failedCount,
            batch.Currency.Code);

        return Result.Success(new SendPayoutsResponse(
            PayoutBatchMapper.ToDto(batch),
            sentCount,
            failedCount,
            AlreadyProcessed: false));
    }

    private async Task<Result<JournalEntryId>> EnsureVendorPayoutEntryAsync(
        PayoutBatch batch,
        PayoutLine line,
        CancellationToken cancellationToken)
    {
        string payoutJournalKey = PayoutLedgerKeys.BuildPayoutJournalKey(line.LineIdempotencyKey);
        JournalEntry? existing = await journalEntryRepository
            .GetByIdempotencyKeyAsync(payoutJournalKey, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return Result.Success(existing.Id);
        }

        PayoutLedgerAccounts accounts = await ledgerAccountProvider
            .GetPayoutAccountsAsync(line.VendorId, line.Amount.Currency, cancellationToken)
            .ConfigureAwait(false);

        Result<JournalEntry> entryResult = JournalEntry.Post(
            referenceType: "VendorPayout",
            referenceId: batch.Id.Value.ToString("D"),
            idempotencyKey: payoutJournalKey,
            description: $"Vendor payout batch {batch.IdempotencyKey} for vendor {line.VendorId:D}",
            lines:
            [
                JournalLineInput.Debit(accounts.VendorPayableId, line.Amount, "Vendor payable debited for bank payout"),
                JournalLineInput.Credit(accounts.ProviderClearingId, line.Amount, "Bank payout clearing liability credited"),
            ],
            timeProvider: timeProvider);

        if (entryResult.IsFailure)
        {
            return entryResult.Error;
        }

        await journalEntryRepository.AddAsync(entryResult.Value, cancellationToken).ConfigureAwait(false);
        return Result.Success(entryResult.Value.Id);
    }

    private async Task<Dictionary<Guid, long>> LoadReservedByOtherOpenBatchesAsync(
        Guid currentBatchId,
        string currencyCode,
        CancellationToken cancellationToken)
    {
        Dictionary<Guid, long> reserved = [];
        if (ledgerReadRepository is null || payoutBatchReadRepository is null)
        {
            return reserved;
        }

        IReadOnlyList<PayoutBatchDto> batches = await payoutBatchReadRepository
            .ListBatchesAsync(status: null, cancellationToken)
            .ConfigureAwait(false);

        foreach (PayoutBatchDto other in batches)
        {
            if (other.Id == currentBatchId
                || !string.Equals(other.CurrencyCode, currencyCode, StringComparison.OrdinalIgnoreCase)
                || other.Status is not (nameof(PayoutBatchStatus.Built) or nameof(PayoutBatchStatus.Reviewed) or nameof(PayoutBatchStatus.Approved) or nameof(PayoutBatchStatus.Sending)))
            {
                continue;
            }

            foreach (PayoutLineDto otherLine in other.Lines)
            {
                if (string.Equals(otherLine.Status, nameof(PayoutLineStatus.Pending), StringComparison.Ordinal))
                {
                    reserved[otherLine.VendorId] = reserved.GetValueOrDefault(otherLine.VendorId, 0L) + otherLine.AmountMinorUnits;
                }
            }
        }

        return reserved;
    }

    private async Task<string?> CheckUnreservedBalanceAsync(
        PayoutLine line,
        Dictionary<Guid, long> reservedByOtherBatches,
        CancellationToken cancellationToken)
    {
        if (ledgerReadRepository is null)
        {
            return null;
        }

        string payoutJournalKey = PayoutLedgerKeys.BuildPayoutJournalKey(line.LineIdempotencyKey);
        if (await journalEntryRepository.GetByIdempotencyKeyAsync(payoutJournalKey, cancellationToken).ConfigureAwait(false) is not null)
        {
            return null;
        }

        VendorBalanceDto? balance = await ledgerReadRepository
            .GetVendorBalanceAsync(line.VendorId, line.Amount.Currency.Code, timeProvider.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false);
        long unreservedAvailable = (balance?.AvailableMinorUnits ?? 0L) - reservedByOtherBatches.GetValueOrDefault(line.VendorId, 0L);

        return line.Amount.MinorUnits > unreservedAvailable
            ? $"Insufficient unreserved VendorPayable balance ({unreservedAvailable} < {line.Amount.MinorUnits} {line.Amount.Currency.Code})."
            : null;
    }
}
