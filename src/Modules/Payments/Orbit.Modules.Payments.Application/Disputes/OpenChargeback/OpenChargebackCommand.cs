using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Domain.Disputes;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.Disputes.OpenChargeback;

internal sealed record OpenChargebackCommand(
    Guid PaymentIntentId,
    Guid SubOrderId,
    Guid VendorId,
    string ProviderName,
    string ProviderDisputeId,
    long DisputedAmountMinorUnits,
    string CurrencyCode,
    string ReasonCode,
    string Reason,
    DateTimeOffset? EvidenceDueAt) : ICommand<OpenChargebackResponse>;

internal sealed record OpenChargebackResponse(
    Guid ChargebackId,
    Guid PaymentIntentId,
    Guid SubOrderId,
    Guid VendorId,
    long DisputedAmountMinorUnits,
    string CurrencyCode,
    string Status,
    Guid? HoldJournalEntryId,
    bool WasDuplicate);

internal sealed class OpenChargebackCommandValidator : AbstractValidator<OpenChargebackCommand>
{
    public OpenChargebackCommandValidator()
    {
        RuleFor(x => x.PaymentIntentId).NotEmpty();
        RuleFor(x => x.SubOrderId).NotEmpty();
        RuleFor(x => x.VendorId).NotEmpty();
        RuleFor(x => x.ProviderName).NotEmpty().MaximumLength(ProviderReference.MaxProviderNameLength);
        RuleFor(x => x.ProviderDisputeId).NotEmpty().MaximumLength(ProviderReference.MaxTransactionIdLength);
        RuleFor(x => x.DisputedAmountMinorUnits).GreaterThan(0);
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
        RuleFor(x => x.ReasonCode).NotEmpty().MaximumLength(Chargeback.MaxReasonCodeLength);
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(Chargeback.MaxReasonLength);
    }
}

internal sealed class OpenChargebackCommandHandler(
    IPaymentIntentRepository paymentIntentRepository,
    IChargebackRepository chargebackRepository,
    IJournalEntryRepository journalEntryRepository,
    IDisputeLedgerAccountProvider disputeAccountProvider,
    IOrderingApi orderingApi,
    TimeProvider timeProvider,
    ILogger<OpenChargebackCommandHandler> logger)
    : ICommandHandler<OpenChargebackCommand, OpenChargebackResponse>
{
    public async Task<Result<OpenChargebackResponse>> HandleAsync(
        OpenChargebackCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.disputes.open_chargeback");
        activity?.SetTag("orbit.payments.payment_intent_id", request.PaymentIntentId);
        activity?.SetTag("orbit.payments.sub_order_id", request.SubOrderId);
        activity?.SetTag("orbit.payments.vendor_id", request.VendorId);

        Result<ProviderReference> providerRefResult = ProviderReference.Create(
            request.ProviderName,
            request.ProviderDisputeId);
        if (providerRefResult.IsFailure)
        {
            return providerRefResult.Error;
        }

        ProviderReference providerRef = providerRefResult.Value;
        Chargeback? existing = await chargebackRepository
            .GetByProviderDisputeAsync(providerRef.ProviderName, providerRef.TransactionId, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return Result.Success(new OpenChargebackResponse(
                existing.Id.Value,
                existing.PaymentIntentId.Value,
                existing.SubOrderId,
                existing.VendorId,
                existing.DisputedAmount.MinorUnits,
                existing.DisputedAmount.Currency.Code,
                existing.Status.ToString(),
                existing.HoldJournalEntryId?.Value,
                WasDuplicate: true));
        }

        PaymentIntent? intent = await paymentIntentRepository
            .GetByIdAsync(PaymentIntentId.From(request.PaymentIntentId), cancellationToken)
            .ConfigureAwait(false);
        if (intent is null)
        {
            return Error.NotFound("Payments.PaymentIntentNotFound", $"Payment intent '{request.PaymentIntentId}' was not found.");
        }

        if (intent.CapturedAmount.MinorUnits <= 0)
        {
            return DisputeErrors.PaymentNotCaptured;
        }

        Result<Currency> currencyResult = Currency.FromCode(request.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return currencyResult.Error;
        }

        Result<Money> disputedMoneyResult = Money.FromMinorUnits(request.DisputedAmountMinorUnits, currencyResult.Value);
        if (disputedMoneyResult.IsFailure)
        {
            return disputedMoneyResult.Error;
        }

        Money disputedAmount = disputedMoneyResult.Value;
        if (disputedAmount.Currency != intent.Amount.Currency)
        {
            return DisputeErrors.CurrencyMismatch;
        }

        SubOrderSummaryDto? subOrder = await orderingApi
            .GetSubOrderSummaryAsync(request.SubOrderId, cancellationToken)
            .ConfigureAwait(false);
        if (subOrder is null)
        {
            return DisputeErrors.SubOrderNotFound;
        }

        if (subOrder.OrderGroupId != intent.OrderGroupId
            || subOrder.StoreId != request.VendorId
            || !string.Equals(subOrder.CurrencyCode, disputedAmount.Currency.Code, StringComparison.OrdinalIgnoreCase))
        {
            return DisputeErrors.SubOrderMismatch;
        }

        IReadOnlyList<Chargeback> priorChargebacks = await chargebackRepository
            .GetByPaymentIntentIdAsync(intent.Id, cancellationToken)
            .ConfigureAwait(false);
        long openDisputedTotal = priorChargebacks
            .Where(cb => cb.Status != ChargebackStatus.Won)
            .Sum(cb => cb.DisputedAmount.MinorUnits);
        if (checked(openDisputedTotal + disputedAmount.MinorUnits) > intent.CapturedAmount.MinorUnits)
        {
            return DisputeErrors.DisputedAmountExceedsCaptured;
        }

        Result<Chargeback> chargebackResult = Chargeback.Open(
            intent.Id,
            intent.OrderGroupId,
            request.SubOrderId,
            request.VendorId,
            providerRef,
            disputedAmount,
            request.ReasonCode,
            request.Reason,
            request.EvidenceDueAt,
            timeProvider);
        if (chargebackResult.IsFailure)
        {
            return chargebackResult.Error;
        }

        Chargeback chargeback = chargebackResult.Value;
        DisputeLedgerAccounts accounts = await disputeAccountProvider
            .GetDisputeAccountsAsync(request.VendorId, disputedAmount.Currency, cancellationToken)
            .ConfigureAwait(false);

        string holdKey = BuildHoldKey(providerRef.ProviderName, providerRef.TransactionId);
        JournalEntry? existingHold = await journalEntryRepository
            .GetByIdempotencyKeyAsync(holdKey, cancellationToken)
            .ConfigureAwait(false);

        JournalEntryId holdEntryId;
        if (existingHold is not null)
        {
            holdEntryId = existingHold.Id;
        }
        else
        {
            Result<JournalEntry> holdEntryResult = JournalEntry.Post(
                referenceType: "ChargebackHold",
                referenceId: chargeback.Id.Value.ToString("D"),
                idempotencyKey: holdKey,
                description: $"Vendor payout hold for chargeback {providerRef.ProviderName}:{providerRef.TransactionId} ({request.ReasonCode})",
                lines:
                [
                    JournalLineInput.Debit(accounts.VendorPayableId, disputedAmount, "Vendor payout held for disputed chargeback amount"),
                    JournalLineInput.Credit(accounts.ChargebackHoldId, disputedAmount, "Disputed funds held pending chargeback resolution"),
                ],
                timeProvider: timeProvider);
            if (holdEntryResult.IsFailure)
            {
                return holdEntryResult.Error;
            }

            holdEntryId = holdEntryResult.Value.Id;
            await journalEntryRepository.AddAsync(holdEntryResult.Value, cancellationToken).ConfigureAwait(false);
        }

        Result attachResult = chargeback.AttachHoldJournalEntry(holdEntryId);
        if (attachResult.IsFailure)
        {
            return attachResult.Error;
        }

        await chargebackRepository.AddAsync(chargeback, cancellationToken).ConfigureAwait(false);

        PaymentsApplicationTelemetry.DisputeOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "open_chargeback"),
            new KeyValuePair<string, object?>("outcome", "ok"));
        PaymentsApplicationTelemetry.ChargebackOpened(
            logger,
            chargeback.Id.Value,
            chargeback.SubOrderId,
            chargeback.VendorId,
            chargeback.DisputedAmount.MinorUnits,
            chargeback.DisputedAmount.Currency.Code,
            chargeback.ReasonCode,
            holdEntryId.Value);

        return Result.Success(new OpenChargebackResponse(
            chargeback.Id.Value,
            chargeback.PaymentIntentId.Value,
            chargeback.SubOrderId,
            chargeback.VendorId,
            chargeback.DisputedAmount.MinorUnits,
            chargeback.DisputedAmount.Currency.Code,
            chargeback.Status.ToString(),
            holdEntryId.Value,
            WasDuplicate: false));
    }

    private static string BuildHoldKey(string providerName, string providerDisputeId)
    {
        string raw = $"cb-hold:{providerName}:{providerDisputeId}";
        if (raw.Length <= JournalEntry.MaxIdempotencyKeyLength)
        {
            return raw;
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return "cb-hold:" + Convert.ToHexStringLower(hash);
    }
}
