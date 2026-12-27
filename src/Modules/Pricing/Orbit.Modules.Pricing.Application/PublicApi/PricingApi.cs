using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Coupons.RedeemCoupon;
using Orbit.Modules.Pricing.Application.Coupons.RevertCouponRedemption;
using Orbit.Modules.Pricing.Application.Engine.PriceCart;
using Orbit.Modules.Pricing.Application.PriceLists.GetSkuPrice;
using Orbit.Modules.Pricing.Application.PriceLists.SetPrice;
using Orbit.Modules.Pricing.Application.Promotions.ReservePromotionBudgets;
using Orbit.Modules.Pricing.Contracts;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.PriceLists;

namespace Orbit.Modules.Pricing.Application.PublicApi;

internal sealed class PricingApi(
    IDispatcher dispatcher,
    IPriceListRepository priceListRepository,
    TimeProvider timeProvider) : IPricingApi
{
    public async Task<PriceCartResultDto> PriceCartAsync(
        PriceCartRequestDto request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Result<PriceSnapshotDto> result = await dispatcher
            .SendAsync(
                new PriceCartCommand(
                    request.CartId,
                    request.BuyerId,
                    request.Lines,
                    request.GovernorateCode,
                    request.CouponCode),
                cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? new PriceCartResultDto(
                Succeeded: true,
                Snapshot: result.Value,
                ErrorCode: null,
                ErrorDescription: null,
                FailedSkuId: null,
                ErrorType: null)
            : new PriceCartResultDto(
                Succeeded: false,
                Snapshot: null,
                ErrorCode: result.Error.Code,
                ErrorDescription: result.Error.Description,
                FailedSkuId: null,
                ErrorType: result.Error.Type.ToString());
    }

    public async Task<SkuPriceDto?> GetSkuPriceAsync(
        Guid skuId,
        CancellationToken cancellationToken)
    {
        Result<SkuPriceDto?> result = await dispatcher
            .SendAsync(new GetSkuPriceQuery(skuId), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess ? result.Value : null;
    }

    public async Task<IReadOnlyList<SkuPriceDto>> GetSkuPricesAsync(
        IReadOnlyCollection<Guid> skuIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(skuIds);
        if (skuIds.Count == 0)
        {
            return [];
        }

        List<SkuId> typedIds = [.. skuIds.Where(static id => id != Guid.Empty).Distinct().Select(SkuId.From)];
        if (typedIds.Count == 0)
        {
            return [];
        }

        IReadOnlyList<PriceList> lists = await priceListRepository
            .GetBySkuIdsAsync(typedIds, cancellationToken)
            .ConfigureAwait(false);

        DateTimeOffset now = timeProvider.GetUtcNow();
        HashSet<SkuId> lookup = [.. typedIds];
        List<SkuPriceDto> results = [];

        foreach (PriceList list in lists)
        {
            foreach (PriceEntry entry in list.Entries)
            {
                if (lookup.Contains(entry.SkuId) && entry.IsEffectiveAt(now))
                {
                    results.Add(SetPriceCommandHandler.ToDto(list, entry));
                }
            }
        }

        return results;
    }

    public async Task<RedeemCouponResultDto> RedeemCouponAsync(
        RedeemCouponRequestDto request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Result<RedeemCouponResultDto> result = await dispatcher
            .SendAsync(
                new RedeemCouponCommand(
                    request.CouponId,
                    request.BuyerId,
                    request.OrderGroupId,
                    request.DiscountAmountMinorUnits,
                    request.CurrencyCode),
                cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? result.Value
            : new RedeemCouponResultDto(
                Succeeded: false,
                RedemptionId: null,
                UsedCountAfter: null,
                GlobalCap: null,
                Exhausted: false,
                ErrorCode: result.Error.Code,
                ErrorDescription: result.Error.Description);
    }

    public async Task<RevertCouponRedemptionResultDto> RevertCouponRedemptionAsync(
        RevertCouponRedemptionRequestDto request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Result<RevertCouponRedemptionResultDto> result = await dispatcher
            .SendAsync(
                new RevertCouponRedemptionCommand(
                    request.OrderGroupId,
                    request.Reason,
                    request.StoreId,
                    request.RedemptionId),
                cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? result.Value
            : new RevertCouponRedemptionResultDto(0, 0);
    }

    public async Task<ReservePromotionBudgetsResultDto> ReservePromotionBudgetsAsync(
        ReservePromotionBudgetsRequestDto request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Result<ReservePromotionBudgetsResultDto> result = await dispatcher
            .SendAsync(
                new ReservePromotionBudgetsCommand(
                    request.OrderGroupId,
                    request.BuyerId,
                    request.Lines),
                cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? result.Value
            : new ReservePromotionBudgetsResultDto(
                Succeeded: false,
                UsageIds: [],
                FailedPromotionId: null,
                ErrorCode: result.Error.Code,
                ErrorDescription: result.Error.Description);
    }

    public async Task<ReleasePromotionBudgetsResultDto> ReleasePromotionBudgetsAsync(
        ReleasePromotionBudgetsRequestDto request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Result<RevertCouponRedemptionResultDto> result = await dispatcher
            .SendAsync(
                new RevertCouponRedemptionCommand(
                    request.OrderGroupId,
                    request.Reason,
                    request.StoreId,
                    RedemptionId: null,
                    PromotionBudgetsOnly: true),
                cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? new ReleasePromotionBudgetsResultDto(result.Value.RevertedPromotionBudgetCount)
            : new ReleasePromotionBudgetsResultDto(0);
    }
}
