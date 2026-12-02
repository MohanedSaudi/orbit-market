using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.PaymentIntents.VoidAuthorization;

internal sealed class VoidAuthorizationCommandHandler(
    IPaymentIntentRepository paymentIntentRepository,
    IPaymentProviderGateway providerGateway,
    TimeProvider timeProvider,
    ILogger<VoidAuthorizationCommandHandler> logger)
    : ICommandHandler<VoidAuthorizationCommand, PaymentOperationResultDto>
{
    public async Task<Result<PaymentOperationResultDto>> HandleAsync(
        VoidAuthorizationCommand request,
        CancellationToken cancellationToken)
    {
        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.void");

        PaymentIntent? intent = await paymentIntentRepository
            .GetByIdAsync(PaymentIntentId.From(request.PaymentIntentId), cancellationToken)
            .ConfigureAwait(false);
        if (intent is null)
        {
            return Error.NotFound("Payments.PaymentIntentNotFound", $"Payment intent '{request.PaymentIntentId}' was not found.");
        }

        if (intent.CapturedAmount.MinorUnits > 0)
        {
            return PaymentErrors.VoidAfterCapture;
        }

        if (intent.Status is not (PaymentStatus.Pending or PaymentStatus.Authorized))
        {
            return PaymentErrors.InvalidStatusTransition(intent.Status, PaymentStatus.Voided);
        }

        string normalizedReason = request.Reason.Trim();
        string normalizedKey = request.IdempotencyKey.Trim();

        if (intent.ProviderReference is not null)
        {
            Result<ProviderOperationResult> providerResult = await providerGateway.VoidAuthorizationAsync(
                new ProviderVoidPaymentRequest(intent.Id, intent.ProviderReference, normalizedReason, normalizedKey),
                cancellationToken).ConfigureAwait(false);
            if (providerResult.IsFailure)
            {
                return providerResult.Error;
            }
        }

        Result voidResult = intent.Void(normalizedReason, timeProvider);
        if (voidResult.IsFailure)
        {
            return voidResult.Error;
        }

        string status = intent.Status.ToString();
        PaymentsApplicationTelemetry.PaymentOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "void"),
            new KeyValuePair<string, object?>("outcome", "ok"));
        PaymentsApplicationTelemetry.PaymentOperationCompleted(logger, "void", intent.Id.Value, status);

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
