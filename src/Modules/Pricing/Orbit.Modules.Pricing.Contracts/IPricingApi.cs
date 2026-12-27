using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Pricing.Contracts;

public interface IPricingApi
{
    Task<PriceCartResultDto> PriceCartAsync(
        PriceCartRequestDto request,
        CancellationToken cancellationToken);

    Task<SkuPriceDto?> GetSkuPriceAsync(
        Guid skuId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<SkuPriceDto>> GetSkuPricesAsync(
        IReadOnlyCollection<Guid> skuIds,
        CancellationToken cancellationToken);

    Task<RedeemCouponResultDto> RedeemCouponAsync(
        RedeemCouponRequestDto request,
        CancellationToken cancellationToken) =>
        Task.FromException<RedeemCouponResultDto>(
            new NotSupportedException("RedeemCouponAsync is not implemented by this IPricingApi double."));

    Task<RevertCouponRedemptionResultDto> RevertCouponRedemptionAsync(
        RevertCouponRedemptionRequestDto request,
        CancellationToken cancellationToken) =>
        Task.FromException<RevertCouponRedemptionResultDto>(
            new NotSupportedException("RevertCouponRedemptionAsync is not implemented by this IPricingApi double."));

    Task<ReservePromotionBudgetsResultDto> ReservePromotionBudgetsAsync(
        ReservePromotionBudgetsRequestDto request,
        CancellationToken cancellationToken) =>
        Task.FromException<ReservePromotionBudgetsResultDto>(
            new NotSupportedException("ReservePromotionBudgetsAsync is not implemented by this IPricingApi double."));

    Task<ReleasePromotionBudgetsResultDto> ReleasePromotionBudgetsAsync(
        ReleasePromotionBudgetsRequestDto request,
        CancellationToken cancellationToken) =>
        Task.FromException<ReleasePromotionBudgetsResultDto>(
            new NotSupportedException("ReleasePromotionBudgetsAsync is not implemented by this IPricingApi double."));
}
