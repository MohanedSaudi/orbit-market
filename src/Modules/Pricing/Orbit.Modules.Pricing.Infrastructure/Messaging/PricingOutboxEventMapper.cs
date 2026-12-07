using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Domain.Coupons.Events;
using Orbit.Modules.Pricing.Domain.PriceLists.Events;
using Orbit.Modules.Pricing.Domain.Promotions.Events;

namespace Orbit.Modules.Pricing.Infrastructure.Messaging;

internal sealed class PricingOutboxEventMapper : IOutboxEventMapper
{
    public OutboxEventDescriptor? Map(IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);

        return domainEvent switch
        {
            PriceChangedDomainEvent e => OutboxEventDescriptor.Create(
                PricingEventTypes.PriceChanged,
                new PriceChangedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.PriceListId.Value,
                    e.PriceEntryId.Value,
                    e.StoreId,
                    e.SkuId.Value,
                    e.PreviousUnitPrice?.MinorUnits,
                    e.NewUnitPrice.MinorUnits,
                    e.NewUnitPrice.Currency.Code),
                e.Version),

            CouponRedeemedDomainEvent e => OutboxEventDescriptor.Create(
                PricingEventTypes.CouponRedeemed,
                new CouponRedeemedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.RedemptionId.Value,
                    e.CouponId.Value,
                    e.StoreId,
                    e.CouponCode,
                    e.BuyerId,
                    e.OrderGroupId,
                    e.DiscountAmount.MinorUnits,
                    e.DiscountAmount.Currency.Code),
                e.Version),

            CouponRedemptionRevertedDomainEvent e => OutboxEventDescriptor.Create(
                PricingEventTypes.CouponRedemptionReverted,
                new CouponRedemptionRevertedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.RedemptionId.Value,
                    e.CouponId.Value,
                    e.StoreId,
                    e.CouponCode,
                    e.BuyerId,
                    e.OrderGroupId,
                    e.DiscountAmount.MinorUnits,
                    e.DiscountAmount.Currency.Code,
                    e.Reason),
                e.Version),

            CouponExhaustedDomainEvent e => OutboxEventDescriptor.Create(
                PricingEventTypes.CouponExhausted,
                new CouponExhaustedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.CouponId.Value,
                    e.StoreId,
                    e.CouponCode,
                    e.GlobalCap,
                    e.UsedCount),
                e.Version),

            PromotionExpiredDomainEvent e => OutboxEventDescriptor.Create(
                PricingEventTypes.PromotionExpired,
                new PromotionExpiredIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.PromotionId.Value,
                    e.StoreId,
                    e.CampaignId,
                    e.Name,
                    e.EndedAt,
                    e.TargetSkuIds),
                e.Version),

            _ => null,
        };
    }
}
