using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.Modules.Ordering.Application.Checkout;

/// <summary>
/// Executes idempotent checkout saga compensation steps inside the consumer host's ambient transaction.
/// </summary>
internal sealed class CheckoutSagaCompensation(
    IInventoryCheckoutGateway inventoryGateway,
    IPaymentsCheckoutGateway paymentsGateway,
    TimeProvider timeProvider,
    ILogger<CheckoutSagaCompensation> logger)
{
    public const string LateAuthorizationReason = "LatePaymentAuthorized";

    private static readonly HashSet<string> IdempotentReservationErrorCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Inventory.ReservationNotFound",
        "Inventory.ReservationAlreadyReleased",
        "Inventory.ReservationAlreadyExpired",
        "Inventory.InvalidReservationStatus",
    };

    private static readonly HashSet<string> IdempotentVoidErrorCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Payments.PaymentIntentNotFound",
        "Payment.InvalidStatusTransition",
    };

    public async Task CompensateAsync(
        OrderGroup orderGroup,
        string reason,
        bool isExpired,
        bool voidPayment,
        Guid? alreadyExpiredReservationId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(orderGroup);

        Result begin = orderGroup.BeginCompensation(reason, isExpired, timeProvider);
        if (begin.IsFailure)
        {
            return;
        }

        if (orderGroup.Step is CheckoutStep.Rejected or CheckoutStep.Expired)
        {
            return;
        }

        if (CheckoutPolicy.RequiresStockRelease(orderGroup))
        {
            foreach (Guid reservationId in orderGroup.ReservationIds)
            {
                if (alreadyExpiredReservationId.HasValue && reservationId == alreadyExpiredReservationId.Value)
                {
                    continue;
                }

                Result<ReservationOperationResultDto> release = await inventoryGateway
                    .ReleaseReservationAsync(reservationId, reason, cancellationToken)
                    .ConfigureAwait(false);

                if (release.IsFailure)
                {
                    throw new InvalidOperationException(
                        $"Failed to release reservation '{reservationId}' for OrderGroup '{orderGroup.Id.Value}': {release.Error.Code} ({release.Error.Description}).");
                }

                if (!release.Value.Succeeded &&
                    (string.IsNullOrWhiteSpace(release.Value.ErrorCode) ||
                     !IdempotentReservationErrorCodes.Contains(release.Value.ErrorCode)))
                {
                    throw new InvalidOperationException(
                        $"Inventory rejected release of reservation '{reservationId}': {release.Value.ErrorCode} ({release.Value.ErrorDescription}).");
                }
            }

            Result recordReleased = orderGroup.RecordStockReleased(timeProvider);
            if (recordReleased.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Failed to record stock release for OrderGroup '{orderGroup.Id.Value}': {recordReleased.Error.Code}.");
            }
        }

        if (CheckoutPolicy.RequiresCouponReversion(orderGroup))
        {
            Result recordCoupon = orderGroup.RecordCouponReverted(timeProvider);
            if (recordCoupon.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Failed to record coupon reversion for OrderGroup '{orderGroup.Id.Value}': {recordCoupon.Error.Code}.");
            }
        }

        if (CheckoutPolicy.RequiresPaymentVoid(orderGroup))
        {
            if (voidPayment && orderGroup.PaymentIntentId.HasValue)
            {
                await VoidPaymentOrThrowOnTransientAsync(
                    orderGroup.Id.Value,
                    orderGroup.PaymentIntentId.Value,
                    reason,
                    $"saga-void:{orderGroup.Id.Value:N}:{orderGroup.PaymentIntentId.Value:N}",
                    cancellationToken).ConfigureAwait(false);
            }

            Result recordVoided = orderGroup.RecordPaymentVoided(timeProvider);
            if (recordVoided.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Failed to record payment void for OrderGroup '{orderGroup.Id.Value}': {recordVoided.Error.Code}.");
            }
        }

        Result finalized = orderGroup.FinalizeCompensation(timeProvider);
        if (finalized.IsFailure)
        {
            throw new InvalidOperationException(
                $"Failed to finalize compensation for OrderGroup '{orderGroup.Id.Value}': {finalized.Error.Code}.");
        }

        CheckoutTelemetry.CheckoutCompensatedCounter.Add(
            1,
            new KeyValuePair<string, object?>("is_expired", isExpired));
        CheckoutTelemetry.CheckoutCompensated(logger, orderGroup.Id.Value, isExpired, reason);
    }

    public async Task VoidLateAuthorizationAsync(
        Guid orderGroupId,
        Guid paymentIntentId,
        CancellationToken cancellationToken)
    {
        await VoidPaymentOrThrowOnTransientAsync(
            orderGroupId,
            paymentIntentId,
            LateAuthorizationReason,
            $"late-void:{orderGroupId:N}:{paymentIntentId:N}",
            cancellationToken).ConfigureAwait(false);

        CheckoutTelemetry.LateAuthVoidedCounter.Add(1);
        CheckoutTelemetry.LateAuthorizationVoided(logger, orderGroupId, paymentIntentId);
    }

    private async Task VoidPaymentOrThrowOnTransientAsync(
        Guid orderGroupId,
        Guid paymentIntentId,
        string reason,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        Result<PaymentOperationResultDto> voidResult = await paymentsGateway
            .VoidAuthorizationAsync(
                new VoidAuthorizationRequestDto(paymentIntentId, reason, idempotencyKey),
                cancellationToken)
            .ConfigureAwait(false);

        if (voidResult.IsFailure)
        {
            throw new InvalidOperationException(
                $"Failed to void payment '{paymentIntentId}' for OrderGroup '{orderGroupId}': {voidResult.Error.Code} ({voidResult.Error.Description}).");
        }

        if (!voidResult.Value.Succeeded &&
            (string.IsNullOrWhiteSpace(voidResult.Value.ErrorCode) ||
             !IdempotentVoidErrorCodes.Contains(voidResult.Value.ErrorCode)))
        {
            throw new InvalidOperationException(
                $"Payments rejected void for '{paymentIntentId}': {voidResult.Value.ErrorCode} ({voidResult.Value.ErrorDescription}).");
        }
    }
}
