using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Pricing.Application.Abstractions;

internal interface IPricingReadStore
{
    Task<PromotionDto?> GetPromotionByIdAsync(Guid promotionId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PromotionDto>> ListPromotionsAsync(
        Guid? storeId,
        bool activeOnly,
        DateTimeOffset asOfUtc,
        int limit,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PlatformCampaignDto>> ListPlatformCampaignsAsync(
        bool activeOnly,
        int limit,
        CancellationToken cancellationToken);

    Task<CouponDto?> GetCouponByIdAsync(Guid couponId, CancellationToken cancellationToken);

    Task<IReadOnlyList<CouponDto>> ListCouponsAsync(
        Guid? storeId,
        bool activeOnly,
        int limit,
        CancellationToken cancellationToken);
}
