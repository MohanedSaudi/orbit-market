using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Pricing.Application.Coupons.RevertCouponRedemption;

internal sealed record RevertCouponRedemptionCommand(
    Guid OrderGroupId,
    string Reason,
    Guid? StoreId = null,
    Guid? RedemptionId = null,
    bool PromotionBudgetsOnly = false) : ICommand<RevertCouponRedemptionResultDto>;
