using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.PaymentIntents.RefundPayment;

internal sealed class RefundPaymentCommandHandler(
    IPaymentIntentRepository paymentIntentRepository,
    IPaymentProviderGateway providerGateway,
    PaymentLedgerPoster ledgerPoster,
    TimeProvider timeProvider,
    ILogger<RefundPaymentCommandHandler> logger)
    : ICommandHandler<RefundPaymentCommand, PaymentOperationResultDto>
{
    public async Task<Result<PaymentOperationResultDto>> HandleAsync(
        RefundPaymentCommand request,
        CancellationToken cancellationToken)
    {
        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.refund");

        PaymentIntent? intent = await paymentIntentRepository
            .GetByIdAsync(PaymentIntentId.From(request.PaymentIntentId), cancellationToken)
            .ConfigureAwait(false);
        if (intent is null)
        {
            return Error.NotFound("Payments.PaymentIntentNotFound", $"Payment intent '{request.PaymentIntentId}' was not found.");
        }

        Result<Currency> currencyResult = Currency.FromCode(request.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return currencyResult.Error;
        }

        Result<Money> moneyResult = Money.FromMinorUnits(request.AmountMinorUnits, currencyResult.Value);
        if (moneyResult.IsFailure)
        {
            return moneyResult.Error;
        }

        Money amount = moneyResult.Value;
        if (amount.Currency != intent.Amount.Currency)
        {
            return PaymentErrors.CurrencyMismatch;
        }

        if (intent.Status is PaymentStatus.Pending or PaymentStatus.Voided or PaymentStatus.Failed)
        {
            return PaymentErrors.InvalidStatusTransition(intent.Status, PaymentStatus.Refunded);
        }

        if (amount.MinorUnits > intent.RemainingRefundableAmount.MinorUnits)
        {
            return PaymentErrors.RefundExceedsCapture;
        }

        if (intent.ProviderReference is null)
        {
            return Error.Conflict("Payments.MissingProviderReference", "Payment intent has no provider reference to refund.");
        }

        string normalizedReason = request.Reason.Trim();
        string normalizedKey = request.IdempotencyKey.Trim();

        Result<ProviderOperationResult> providerResult = await providerGateway.RefundPaymentAsync(
            new ProviderRefundPaymentRequest(intent.Id, intent.ProviderReference, amount, normalizedReason, normalizedKey),
            cancellationToken).ConfigureAwait(false);
        if (providerResult.IsFailure)
        {
            return providerResult.Error;
        }

        Result refundResult = intent.Refund(amount, normalizedReason, providerResult.Value.ProviderReference, timeProvider);
        if (refundResult.IsFailure)
        {
            return refundResult.Error;
        }

        Result ledgerResult = await ledgerPoster.PostRefundAsync(
            intent,
            amount,
            normalizedKey,
            normalizedReason,
            cancellationToken).ConfigureAwait(false);
        if (ledgerResult.IsFailure)
        {
            return ledgerResult.Error;
        }

        string status = intent.Status.ToString();
        PaymentsApplicationTelemetry.PaymentOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "refund"),
            new KeyValuePair<string, object?>("outcome", "ok"));
        PaymentsApplicationTelemetry.PaymentOperationCompleted(logger, "refund", intent.Id.Value, status);

        return Result.Success(new PaymentOperationResultDto(
            Succeeded: true,
            PaymentIntentId: intent.Id.Value,
            Status: status,
            CapturedAmountMinorUnits: intent.CapturedAmount.MinorUnits,
            RefundedAmountMinorUnits: intent.RefundedAmount.MinorUnits,
            ErrorCode: null,
            ErrorDescription: null));
    }
}
