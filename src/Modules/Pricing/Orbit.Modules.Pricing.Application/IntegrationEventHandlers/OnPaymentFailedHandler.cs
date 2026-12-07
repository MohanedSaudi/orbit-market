using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Application.Coupons.RevertCouponRedemption;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Pricing.Domain.Promotions;

namespace Orbit.Modules.Pricing.Application.IntegrationEventHandlers;

internal sealed class OnPaymentFailedHandler(
    ICouponRepository couponRepository,
    IPromotionRepository promotionRepository,
    IAtomicCouponCounter atomicCouponCounter,
    TimeProvider timeProvider,
    ILogger<RevertCouponRedemptionCommandHandler> logger)
    : IIntegrationEventHandler<PaymentFailedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<PaymentFailedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        PaymentFailedIntegrationEvent message = context.Message;

        if (message.OrderGroupId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException(
                "PaymentFailed event has an empty OrderGroupId.");
        }

        string reason = string.IsNullOrWhiteSpace(message.Reason)
            ? "PaymentFailed"
            : $"PaymentFailed: {message.Reason.Trim()}";

        RevertCouponRedemptionCommandHandler reverter = new(
            couponRepository,
            promotionRepository,
            atomicCouponCounter,
            timeProvider,
            logger);

        Result<RevertCouponRedemptionResultDto> result = await reverter
            .RevertInCurrentTransactionAsync(
                message.OrderGroupId,
                reason,
                storeId: null,
                redemptionId: null,
                cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            throw new InvalidOperationException(
                $"Failed to revert coupon/promotion usage for PaymentFailed (OrderGroup '{message.OrderGroupId}'): {result.Error.Code}.");
        }
    }
}
