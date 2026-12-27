using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Domain.Commission;
using Orbit.Modules.Payments.Domain.Ledger;

namespace Orbit.Modules.Payments.Application.Ledger.ReverseEntry;

internal sealed record PostReturnReversalCommand(
    Guid ReturnRequestId,
    Guid SubOrderId,
    Guid VendorId,
    long RefundMinorUnits,
    long CommissionReversalMinorUnits,
    string CurrencyCode,
    string IdempotencyKey,
    string Description) : ICommand<Guid>;

internal sealed class PostReturnReversalCommandValidator : AbstractValidator<PostReturnReversalCommand>
{
    public PostReturnReversalCommandValidator()
    {
        RuleFor(x => x.ReturnRequestId).NotEmpty();
        RuleFor(x => x.SubOrderId).NotEmpty();
        RuleFor(x => x.VendorId).NotEmpty();
        RuleFor(x => x.RefundMinorUnits).GreaterThan(0);
        RuleFor(x => x.CommissionReversalMinorUnits)
            .GreaterThanOrEqualTo(0)
            .LessThanOrEqualTo(x => x.RefundMinorUnits);
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
        RuleFor(x => x.IdempotencyKey).NotEmpty().MaximumLength(JournalEntry.MaxIdempotencyKeyLength);
        RuleFor(x => x.Description).NotEmpty().MaximumLength(JournalEntry.MaxDescriptionLength);
    }
}

internal sealed class PostReturnReversalCommandHandler(
    IPlatformLedgerAccountProvider platformAccountProvider,
    ISettlementLedgerAccountProvider settlementAccountProvider,
    IJournalEntryRepository journalEntryRepository,
    TimeProvider timeProvider,
    ILogger<PostReturnReversalCommandHandler> logger)
    : ICommandHandler<PostReturnReversalCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(
        PostReturnReversalCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.post_return_reversal");
        activity?.SetTag("orbit.payments.return_request_id", request.ReturnRequestId);
        activity?.SetTag("orbit.payments.sub_order_id", request.SubOrderId);
        activity?.SetTag("orbit.payments.vendor_id", request.VendorId);

        string normalizedKey = request.IdempotencyKey.Trim();
        JournalEntry? existing = await journalEntryRepository
            .GetByIdempotencyKeyAsync(normalizedKey, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return Result.Success(existing.Id.Value);
        }

        if (request.RefundMinorUnits <= 0
            || request.CommissionReversalMinorUnits < 0
            || request.CommissionReversalMinorUnits > request.RefundMinorUnits)
        {
            return LedgerErrors.InvalidLineAmount;
        }

        Result<Currency> currencyResult = Currency.FromCode(request.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return currencyResult.Error;
        }

        Currency currency = currencyResult.Value;
        Money refundMoney = Money.FromMinorUnits(request.RefundMinorUnits, currency).Value;
        long vendorDebitMinorUnits = request.RefundMinorUnits - request.CommissionReversalMinorUnits;

        PlatformLedgerAccounts platform = await platformAccountProvider
            .GetCaptureAndRefundAccountsAsync(currency, cancellationToken)
            .ConfigureAwait(false);
        SettlementLedgerAccounts settlement = await settlementAccountProvider
            .GetSettlementAccountsAsync(request.VendorId, currency, cancellationToken)
            .ConfigureAwait(false);

        List<JournalLineInput> lines = new(capacity: 3);
        if (request.CommissionReversalMinorUnits > 0)
        {
            Money commissionMoney = Money.FromMinorUnits(request.CommissionReversalMinorUnits, currency).Value;
            lines.Add(JournalLineInput.Debit(
                settlement.CommissionRevenueId,
                commissionMoney,
                "Proportional platform commission reversed on return"));
        }

        if (vendorDebitMinorUnits > 0)
        {
            Money vendorDebitMoney = Money.FromMinorUnits(vendorDebitMinorUnits, currency).Value;
            lines.Add(JournalLineInput.Debit(
                settlement.VendorPayableId,
                vendorDebitMoney,
                "Vendor payable debited on return (receivable if balance negative)"));
        }

        lines.Add(JournalLineInput.Credit(
            platform.PlatformCashId,
            refundMoney,
            "Gateway cash refunded to buyer on return"));

        Result<JournalEntry> entryResult = JournalEntry.Post(
            referenceType: "ReturnReversal",
            referenceId: request.ReturnRequestId.ToString("D"),
            idempotencyKey: normalizedKey,
            description: request.Description,
            lines: lines,
            timeProvider: timeProvider);
        if (entryResult.IsFailure)
        {
            return entryResult.Error;
        }

        JournalEntry entry = entryResult.Value;
        await journalEntryRepository.AddAsync(entry, cancellationToken).ConfigureAwait(false);

        PaymentsApplicationTelemetry.PaymentOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "return_reversal"),
            new KeyValuePair<string, object?>("outcome", "ok"));
        PaymentsApplicationTelemetry.ReturnReversalPosted(
            logger,
            request.ReturnRequestId,
            request.SubOrderId,
            request.VendorId,
            entry.Id.Value,
            request.RefundMinorUnits,
            request.CommissionReversalMinorUnits,
            vendorDebitMinorUnits,
            currency.Code);

        return Result.Success(entry.Id.Value);
    }
}

internal sealed record ReturnCommissionReversalBreakdown(
    Money RefundAmount,
    Money CommissionReversal,
    Money VendorDebit);

internal static class ReturnCommissionReversalCalculator
{
    public static Result<ReturnCommissionReversalBreakdown> Calculate(
        SubOrderSummaryDto subOrder,
        Currency currency,
        long refundMinorUnits,
        long? settledCommissionMinorUnits = null)
    {
        ArgumentNullException.ThrowIfNull(subOrder);
        ArgumentNullException.ThrowIfNull(currency);

        if (refundMinorUnits <= 0 || refundMinorUnits > subOrder.TotalMinorUnits)
        {
            return Error.Validation(
                "Ledger.InvalidReturnRefundAmount",
                $"Return refund amount '{refundMinorUnits}' must be between 1 and sub-order total '{subOrder.TotalMinorUnits}'.");
        }

        Result<EscrowSettlementBreakdown> settlementResult = EscrowSettlementCalculator.Calculate(subOrder, currency);
        if (settlementResult.IsFailure)
        {
            return settlementResult.Error;
        }

        long maxCommission = settledCommissionMinorUnits.HasValue
            ? Math.Max(0L, settledCommissionMinorUnits.Value)
            : settlementResult.Value.Commission.MinorUnits;

        long goodsRefundMinorUnits = Math.Min(refundMinorUnits, subOrder.SubtotalMinorUnits);
        long commissionReversalMinorUnits = 0L;

        if (maxCommission > 0 && goodsRefundMinorUnits > 0 && subOrder.SubtotalMinorUnits > 0)
        {
            if (goodsRefundMinorUnits == subOrder.SubtotalMinorUnits)
            {
                commissionReversalMinorUnits = maxCommission;
            }
            else
            {
                List<OrderLineDto> matchedLines =
                [
                    .. subOrder.Lines.Where(l => !l.IsCancelled && l.PriceSnapshot.NetAmountMinorUnits == goodsRefundMinorUnits),
                ];

                if (matchedLines.Count == 1)
                {
                    OrderLineDto matchedLine = matchedLines[0];
                    Result<Quantity> qtyResult = Quantity.Create(matchedLine.Quantity);
                    if (qtyResult.IsFailure)
                    {
                        return qtyResult.Error;
                    }

                    Money lineNet = Money.FromMinorUnits(matchedLine.PriceSnapshot.NetAmountMinorUnits, currency).Value;
                    Money lineMinFee = Money.FromMinorUnits(matchedLine.PriceSnapshot.MinItemCommissionFeeMinorUnits, currency).Value;
                    Result<Money> lineCommission = CommissionRateResolver.CalculateLineCommission(
                        lineNet,
                        qtyResult.Value,
                        matchedLine.PriceSnapshot.CommissionRate,
                        lineMinFee);
                    if (lineCommission.IsFailure)
                    {
                        return lineCommission.Error;
                    }

                    commissionReversalMinorUnits = lineCommission.Value.MinorUnits;
                }
                else
                {
                    decimal exactCommission = (decimal)maxCommission * goodsRefundMinorUnits / subOrder.SubtotalMinorUnits;
                    commissionReversalMinorUnits = Money.RoundBankers(exactCommission);
                }
            }
        }

        commissionReversalMinorUnits = Math.Clamp(commissionReversalMinorUnits, 0L, Math.Min(maxCommission, refundMinorUnits));
        long vendorDebitMinorUnits = refundMinorUnits - commissionReversalMinorUnits;

        return Result.Success(new ReturnCommissionReversalBreakdown(
            Money.FromMinorUnits(refundMinorUnits, currency).Value,
            Money.FromMinorUnits(commissionReversalMinorUnits, currency).Value,
            Money.FromMinorUnits(vendorDebitMinorUnits, currency).Value));
    }
}
