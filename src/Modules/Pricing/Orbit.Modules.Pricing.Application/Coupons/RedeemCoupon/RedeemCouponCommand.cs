using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Pricing.Application.Coupons.RedeemCoupon;

internal sealed record RedeemCouponCommand(
    Guid CouponId,
    Guid BuyerId,
    Guid OrderGroupId,
    long DiscountAmountMinorUnits,
    string CurrencyCode) : ICommand<RedeemCouponResultDto>;
