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

internal sealed class OnOrderGroupRejectedHandler(
    ICouponRepository couponRepository,
    IPromotionRepository promotionRepository,
    IAtomicCouponCounter atomicCouponCounter,
    TimeProvider timeProvider,
    ILogger<RevertCouponRedemptionCommandHandler> logger)
    : IIntegrationEventHandler<OrderGroupRejectedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<OrderGroupRejectedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        OrderGroupRejectedIntegrationEvent message = context.Message;

        if (message.OrderGroupId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException(
                "OrderGroupRejected event has an empty OrderGroupId.");
        }

        string reason = string.IsNullOrWhiteSpace(message.Reason)
            ? "OrderGroupRejected"
            : $"OrderGroupRejected: {message.Reason.Trim()}";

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
                $"Failed to revert coupon/promotion usage for OrderGroupRejected (OrderGroup '{message.OrderGroupId}'): {result.Error.Code}.");
        }
    }
}
