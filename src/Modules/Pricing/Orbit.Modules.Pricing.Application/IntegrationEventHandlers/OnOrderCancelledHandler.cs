using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Application.Coupons.RevertCouponRedemption;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Pricing.Domain.Promotions;

namespace Orbit.Modules.Pricing.Application.IntegrationEventHandlers;

internal sealed class OnOrderCancelledHandler(
    ICouponRepository couponRepository,
    IPromotionRepository promotionRepository,
    IAtomicCouponCounter atomicCouponCounter,
    TimeProvider timeProvider,
    ILogger<RevertCouponRedemptionCommandHandler> logger)
    : IIntegrationEventHandler<OrderCancelledIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<OrderCancelledIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        OrderCancelledIntegrationEvent message = context.Message;

        if (message.OrderGroupId == Guid.Empty || message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException(
                "OrderCancelled event has an empty OrderGroupId or StoreId.");
        }

        string reason = string.IsNullOrWhiteSpace(message.Reason)
            ? $"OrderCancelled:{message.SubOrderId:D}"
            : $"OrderCancelled:{message.SubOrderId:D}: {message.Reason.Trim()}";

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
                storeId: message.StoreId,
                redemptionId: null,
                cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            throw new InvalidOperationException(
                $"Failed to revert coupon/promotion usage for OrderCancelled (OrderGroup '{message.OrderGroupId}', Store '{message.StoreId}'): {result.Error.Code}.");
        }
    }
}
