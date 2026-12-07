using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Domain.Coupons;

namespace Orbit.Modules.Pricing.Application.Coupons.RedeemCoupon;

internal sealed class RedeemCouponCommandHandler(
    ICouponRepository couponRepository,
    IAtomicCouponCounter atomicCouponCounter,
    IPricingOutbox outbox,
    TimeProvider timeProvider,
    ILogger<RedeemCouponCommandHandler> logger)
    : ICommandHandler<RedeemCouponCommand, RedeemCouponResultDto>
{
    public async Task<Result<RedeemCouponResultDto>> HandleAsync(
        RedeemCouponCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PricingTelemetry.ActivitySource.StartActivity("pricing.redeem_coupon");
        activity?.SetTag("orbit.pricing.coupon_id", request.CouponId);
        activity?.SetTag("orbit.pricing.buyer_id", request.BuyerId);
        activity?.SetTag("orbit.pricing.order_group_id", request.OrderGroupId);

        Result<Currency> currencyResult = Currency.FromCode(request.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return Result.Failure<RedeemCouponResultDto>(currencyResult.Error);
        }

        Result<Money> discountResult = Money.FromMinorUnits(request.DiscountAmountMinorUnits, currencyResult.Value);
        if (discountResult.IsFailure)
        {
            return Result.Failure<RedeemCouponResultDto>(discountResult.Error);
        }

        CouponId couponId = CouponId.From(request.CouponId);
        CouponRedemption? existing = await couponRepository
            .GetRedemptionByOrderGroupAsync(couponId, request.OrderGroupId, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            PricingTelemetry.CouponRedemptions.Add(1, new KeyValuePair<string, object?>("outcome", "conflict"));
            return Result.Failure<RedeemCouponResultDto>(CouponErrors.RedemptionAlreadyExists);
        }

        AtomicCouponRedeemResult atomicResult = await atomicCouponCounter
            .TryRedeemCouponAsync(couponId, request.BuyerId, cancellationToken)
            .ConfigureAwait(false);

        if (!atomicResult.Succeeded)
        {
            Error error = atomicResult.Error ?? CouponErrors.Exhausted;
            PricingTelemetry.CouponRedemptions.Add(
                1,
                new KeyValuePair<string, object?>("outcome", "rejected"),
                new KeyValuePair<string, object?>("error_code", error.Code));

            return Result.Success(new RedeemCouponResultDto(
                Succeeded: false,
                RedemptionId: null,
                UsedCountAfter: null,
                GlobalCap: null,
                Exhausted: error == CouponErrors.Exhausted,
                ErrorCode: error.Code,
                ErrorDescription: error.Description));
        }

        string couponCode = atomicResult.CouponCode!;
        Result<CouponRedemption> created = CouponRedemption.Create(
            couponId,
            atomicResult.StoreId,
            couponCode,
            request.BuyerId,
            request.OrderGroupId,
            discountResult.Value,
            timeProvider);

        if (created.IsFailure)
        {
            return Result.Failure<RedeemCouponResultDto>(created.Error);
        }

        CouponRedemption redemption = created.Value;
        couponRepository.AddRedemption(redemption);

        if (atomicResult.JustExhausted && atomicResult.GlobalCap.HasValue)
        {
            DateTimeOffset now = timeProvider.GetUtcNow();
            Guid eventId = StronglyTypedId.NewGuid(timeProvider);
            CouponExhaustedIntegrationEvent exhaustedEvent = new(
                eventId,
                now,
                couponId.Value,
                atomicResult.StoreId,
                couponCode,
                atomicResult.GlobalCap.Value,
                atomicResult.UsedCountAfter);

            await outbox.EnqueueAsync(
                eventId,
                PricingEventTypes.CouponExhausted,
                version: 1,
                now,
                couponId.Value.ToString("D"),
                aggregateVersion: now.ToUnixTimeMilliseconds(),
                exhaustedEvent,
                cancellationToken).ConfigureAwait(false);

            PricingTelemetry.CouponsExhausted.Add(1);
            PricingTelemetry.CouponExhausted(
                logger,
                couponId.Value,
                couponCode,
                atomicResult.StoreId,
                atomicResult.GlobalCap.Value);
        }

        PricingTelemetry.CouponRedemptions.Add(1, new KeyValuePair<string, object?>("outcome", "succeeded"));
        PricingTelemetry.CouponRedeemed(
            logger,
            couponId.Value,
            couponCode,
            request.OrderGroupId,
            request.BuyerId,
            atomicResult.UsedCountAfter,
            atomicResult.GlobalCap);

        return Result.Success(new RedeemCouponResultDto(
            Succeeded: true,
            RedemptionId: redemption.Id.Value,
            UsedCountAfter: atomicResult.UsedCountAfter,
            GlobalCap: atomicResult.GlobalCap,
            Exhausted: atomicResult.JustExhausted,
            ErrorCode: null,
            ErrorDescription: null));
    }
}
