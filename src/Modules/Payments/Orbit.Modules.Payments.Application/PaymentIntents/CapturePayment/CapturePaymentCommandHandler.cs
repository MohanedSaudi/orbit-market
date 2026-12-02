using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.PaymentIntents.CapturePayment;

internal sealed class CapturePaymentCommandHandler(
    IPaymentIntentRepository paymentIntentRepository,
    IPaymentProviderGateway providerGateway,
    PaymentLedgerPoster ledgerPoster,
    TimeProvider timeProvider,
    ILogger<CapturePaymentCommandHandler> logger)
    : ICommandHandler<CapturePaymentCommand, PaymentOperationResultDto>
{
    public async Task<Result<PaymentOperationResultDto>> HandleAsync(
        CapturePaymentCommand request,
        CancellationToken cancellationToken)
    {
        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.capture");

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

        if (intent.Status is not (PaymentStatus.Authorized or PaymentStatus.PartiallyCaptured)
            && !(intent.Status == PaymentStatus.Pending && intent.CaptureMode == CaptureMode.CaptureAtCheckout))
        {
            return PaymentErrors.InvalidStatusTransition(intent.Status, PaymentStatus.Captured);
        }

        if (amount.MinorUnits > intent.RemainingCapturableAmount.MinorUnits)
        {
            return PaymentErrors.CaptureExceedsAuthorized;
        }

        if (intent.ProviderReference is null)
        {
            return Error.Conflict("Payments.MissingProviderReference", "Payment intent has no provider reference to capture.");
        }

        string normalizedKey = request.IdempotencyKey.Trim();
        Result<ProviderOperationResult> providerResult = await providerGateway.CapturePaymentAsync(
            new ProviderCapturePaymentRequest(intent.Id, intent.ProviderReference, amount, normalizedKey),
            cancellationToken).ConfigureAwait(false);
        if (providerResult.IsFailure)
        {
            return providerResult.Error;
        }

        Result captureResult = intent.Capture(amount, providerResult.Value.ProviderReference, timeProvider);
        if (captureResult.IsFailure)
        {
            return captureResult.Error;
        }

        Result ledgerResult = await ledgerPoster.PostCaptureAsync(
            intent,
            amount,
            normalizedKey,
            $"Capture payment for order group {intent.OrderGroupId:D}",
            cancellationToken).ConfigureAwait(false);
        if (ledgerResult.IsFailure)
        {
            return ledgerResult.Error;
        }

        string status = intent.Status.ToString();
        PaymentsApplicationTelemetry.PaymentOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "capture"),
            new KeyValuePair<string, object?>("outcome", "ok"));
        PaymentsApplicationTelemetry.PaymentOperationCompleted(logger, "capture", intent.Id.Value, status);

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
