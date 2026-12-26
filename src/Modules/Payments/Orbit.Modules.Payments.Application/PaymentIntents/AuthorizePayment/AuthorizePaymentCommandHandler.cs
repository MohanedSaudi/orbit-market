using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.PaymentIntents.AuthorizePayment;

internal sealed class AuthorizePaymentCommandHandler(
    IPaymentIntentRepository paymentIntentRepository,
    IPaymentProviderGateway providerGateway,
    TimeProvider timeProvider,
    ILogger<AuthorizePaymentCommandHandler> logger)
    : ICommandHandler<AuthorizePaymentCommand, InitiatePaymentResultDto>
{
    public async Task<Result<InitiatePaymentResultDto>> HandleAsync(
        AuthorizePaymentCommand request,
        CancellationToken cancellationToken)
    {
        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.authorize");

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

        if (!Enum.TryParse(request.PaymentMethod?.Trim(), ignoreCase: true, out PaymentMethod paymentMethod)
            || !Enum.IsDefined(paymentMethod))
        {
            return Error.Validation("Payments.UnsupportedPaymentMethod", $"Payment method '{request.PaymentMethod}' is not supported.");
        }

        PaymentPurpose purpose = PaymentPurpose.OrderCheckout;
        if (!string.IsNullOrWhiteSpace(request.Purpose))
        {
            if (!Enum.TryParse(request.Purpose.Trim(), ignoreCase: true, out purpose)
                || !Enum.IsDefined(purpose))
            {
                return PaymentErrors.UnsupportedPaymentPurpose;
            }
        }

        Guid? normalizedStoreId = purpose == PaymentPurpose.AdTopUp ? request.StoreId : null;
        if (purpose == PaymentPurpose.AdTopUp && (!normalizedStoreId.HasValue || normalizedStoreId.Value == Guid.Empty))
        {
            return PaymentErrors.InvalidStoreId;
        }

        string normalizedKey = request.IdempotencyKey.Trim();
        PaymentIntent? existing = await paymentIntentRepository
            .GetByIdempotencyKeyAsync(normalizedKey, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            if (existing.OrderGroupId != request.OrderGroupId
                || existing.BuyerId != request.BuyerId
                || existing.Amount != moneyResult.Value
                || existing.PaymentMethod != paymentMethod
                || existing.Purpose != purpose
                || existing.StoreId != normalizedStoreId)
            {
                return Error.Conflict(
                    "Payments.IdempotencyKeyConflict",
                    "Idempotency key was already used with different payment parameters.");
            }

            Result<ProviderInitiationResult> replayInit = await providerGateway.InitiatePaymentAsync(
                new ProviderInitiatePaymentRequest(
                    existing.Id,
                    existing.OrderGroupId,
                    existing.BuyerId,
                    existing.Amount,
                    existing.PaymentMethod,
                    normalizedKey),
                cancellationToken).ConfigureAwait(false);

            if (replayInit.IsFailure)
            {
                return replayInit.Error;
            }

            return Result.Success(new InitiatePaymentResultDto(
                Succeeded: true,
                PaymentIntentId: existing.Id.Value,
                CaptureMode: existing.CaptureMode.ToString(),
                ClientToken: replayInit.Value.ClientToken,
                RedirectUrl: replayInit.Value.RedirectUrl,
                ErrorCode: null,
                ErrorDescription: null));
        }

        CaptureMode captureMode = purpose == PaymentPurpose.AdTopUp
            ? CaptureMode.CaptureAtCheckout
            : providerGateway.ResolveCaptureMode(paymentMethod);
        Result<PaymentIntent> createResult = PaymentIntent.Create(
            request.OrderGroupId,
            request.BuyerId,
            moneyResult.Value,
            paymentMethod,
            captureMode,
            normalizedKey,
            timeProvider,
            purpose,
            normalizedStoreId);

        if (createResult.IsFailure)
        {
            return createResult.Error;
        }

        PaymentIntent intent = createResult.Value;
        Result<ProviderInitiationResult> initiation = await providerGateway.InitiatePaymentAsync(
            new ProviderInitiatePaymentRequest(
                intent.Id,
                intent.OrderGroupId,
                intent.BuyerId,
                intent.Amount,
                intent.PaymentMethod,
                normalizedKey),
            cancellationToken).ConfigureAwait(false);

        if (initiation.IsFailure)
        {
            PaymentsApplicationTelemetry.PaymentOperations.Add(
                1,
                new KeyValuePair<string, object?>("operation", "authorize"),
                new KeyValuePair<string, object?>("outcome", "failed"));
            return initiation.Error;
        }

        await paymentIntentRepository.AddAsync(intent, cancellationToken).ConfigureAwait(false);

        string status = intent.Status.ToString();
        PaymentsApplicationTelemetry.PaymentOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "authorize"),
            new KeyValuePair<string, object?>("outcome", "ok"));
        PaymentsApplicationTelemetry.PaymentOperationCompleted(logger, "authorize", intent.Id.Value, status);

        return Result.Success(new InitiatePaymentResultDto(
            Succeeded: true,
            PaymentIntentId: intent.Id.Value,
            CaptureMode: intent.CaptureMode.ToString(),
            ClientToken: initiation.Value.ClientToken,
            RedirectUrl: initiation.Value.RedirectUrl,
            ErrorCode: null,
            ErrorDescription: null));
    }
}
