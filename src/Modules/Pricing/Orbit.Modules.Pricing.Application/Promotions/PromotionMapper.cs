using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Discounts;
using Orbit.Modules.Pricing.Domain.Engine;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Promotions;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Pricing.Application.Promotions;

internal static class PromotionMapper
{
    public static async Task<Result> EnsureStoreAuthorizationAsync(
        IVendorsApi vendorsApi,
        Guid storeId,
        Guid actorUserId,
        bool isAdmin,
        CancellationToken cancellationToken)
    {
        if (isAdmin)
        {
            return Result.Success();
        }

        bool isActive = await vendorsApi
            .IsStoreActiveAsync(storeId, cancellationToken)
            .ConfigureAwait(false);
        if (!isActive)
        {
            return PromotionErrors.UnauthorizedStoreAction;
        }

        bool isMember = await vendorsApi
            .IsStoreMemberAsync(storeId, actorUserId, cancellationToken)
            .ConfigureAwait(false);

        return isMember ? Result.Success() : PromotionErrors.UnauthorizedStoreAction;
    }

    public static async Task<Result> EnsureStoreSkuScopeAsync(
        IPriceListRepository priceListRepository,
        Guid storeId,
        IReadOnlyCollection<Guid> targetSkuIds,
        CancellationToken cancellationToken)
    {
        if (targetSkuIds.Count == 0)
        {
            return Result.Success();
        }

        Guid[] distinctIds = [.. targetSkuIds.Distinct()];
        if (distinctIds.Any(static id => id == Guid.Empty))
        {
            return PromotionErrors.InvalidPromotion;
        }

        SkuId[] skuIds = [.. distinctIds.Select(SkuId.From)];
        IReadOnlyList<PriceList> priceLists = await priceListRepository
            .GetBySkuIdsAsync(skuIds, cancellationToken)
            .ConfigureAwait(false);

        HashSet<SkuId> storeOwnedSkus =
        [
            .. priceLists
                .Where(list => list.StoreId == storeId)
                .SelectMany(list => list.Entries)
                .Select(entry => entry.SkuId),
        ];

        return skuIds.All(storeOwnedSkus.Contains)
            ? Result.Success()
            : PromotionErrors.UnauthorizedSkuScope;
    }

    public static Result<DiscountFunding> ParseFunding(string funding)
    {
        if (string.IsNullOrWhiteSpace(funding))
        {
            return PromotionErrors.InvalidPromotion;
        }

        if (!string.Equals(funding.Trim(), nameof(DiscountFunding.Vendor), StringComparison.OrdinalIgnoreCase))
        {
            return PromotionErrors.PlatformSubsidyNotPermitted;
        }

        return Result.Success(DiscountFunding.Vendor);
    }

    public static Result<(PromotionStage Stage, PromotionStackingGroup StackingGroup, DateRange Window, PromotionBudget Budget, PromotionRule Rule)>
        BuildConfiguration(
            string stageName,
            string stackingGroupName,
            DateTimeOffset startsAt,
            DateTimeOffset endsAt,
            long? totalBudgetMinorUnits,
            string budgetCurrencyCode,
            PromotionRuleDto ruleDto)
    {
        if (!Enum.TryParse(stageName, ignoreCase: true, out PromotionStage stage)
            || !Enum.IsDefined(stage)
            || !Enum.TryParse(stackingGroupName, ignoreCase: true, out PromotionStackingGroup stackingGroup)
            || !Enum.IsDefined(stackingGroup))
        {
            return PromotionErrors.InvalidPromotion;
        }

        Result<DateRange> windowResult = DateRange.Create(startsAt, endsAt);
        if (windowResult.IsFailure)
        {
            return windowResult.Error;
        }

        Result<Currency> budgetCurrency = Currency.FromCode(budgetCurrencyCode);
        if (budgetCurrency.IsFailure)
        {
            return budgetCurrency.Error;
        }

        Money? totalBudget = null;
        if (totalBudgetMinorUnits.HasValue)
        {
            Result<Money> moneyResult = Money.FromMinorUnits(totalBudgetMinorUnits.Value, budgetCurrency.Value);
            if (moneyResult.IsFailure)
            {
                return moneyResult.Error;
            }

            totalBudget = moneyResult.Value;
        }

        Result<PromotionBudget> budgetResult = PromotionBudget.Create(totalBudget, budgetCurrency.Value);
        if (budgetResult.IsFailure)
        {
            return budgetResult.Error;
        }

        Result<PromotionRule> ruleResult = ParseRule(ruleDto);
        if (ruleResult.IsFailure)
        {
            return ruleResult.Error;
        }

        return Result.Success((stage, stackingGroup, windowResult.Value, budgetResult.Value, ruleResult.Value));
    }

    public static Result<PromotionRule> ParseRule(PromotionRuleDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);

        Result<DiscountFunding> funding = ParseFunding(dto.Funding);
        if (funding.IsFailure)
        {
            return funding.Error;
        }

        if (!Enum.TryParse(dto.DiscountKind, ignoreCase: true, out PromotionDiscountKind kind)
            || !Enum.IsDefined(kind))
        {
            return PromotionErrors.InvalidPromotion;
        }

        Result<Currency> currency = Currency.FromCode(dto.CurrencyCode);
        if (currency.IsFailure)
        {
            return currency.Error;
        }

        return PromotionRule.Create(
            kind,
            dto.Percentage,
            dto.AmountMinorUnits,
            dto.MaxDiscountMinorUnits,
            dto.MinimumBasketMinorUnits,
            dto.BuyQuantity,
            dto.GetQuantity,
            currency.Value,
            funding.Value,
            dto.TargetSkuIds);
    }

    public static PromotionDto ToDto(Promotion promotion) =>
        new(
            promotion.Id.Value,
            promotion.StoreId,
            promotion.CampaignId?.Value,
            promotion.Name,
            promotion.Stage.ToString(),
            promotion.StackingGroup.ToString(),
            promotion.Priority,
            promotion.EffectiveWindow.Start,
            promotion.EffectiveWindow.End,
            promotion.Budget.TotalBudgetMinorUnits,
            promotion.Budget.SpentBudgetMinorUnits,
            promotion.Budget.Currency.Code,
            promotion.AllowsCouponStacking,
            promotion.IsActive,
            promotion.ExpiredAt,
            new PromotionRuleDto(
                promotion.Rule.DiscountKind.ToString(),
                promotion.Rule.Percentage,
                promotion.Rule.AmountMinorUnits,
                promotion.Rule.MaxDiscountMinorUnits,
                promotion.Rule.MinimumBasketMinorUnits,
                promotion.Rule.BuyQuantity,
                promotion.Rule.GetQuantity,
                promotion.Rule.Currency.Code,
                promotion.Rule.Funding.ToString(),
                promotion.Rule.TargetSkuIds),
            promotion.CreatedAt,
            promotion.UpdatedAt);

    public static PlatformCampaignDto ToDto(PlatformCampaign campaign) =>
        new(
            campaign.Id.Value,
            campaign.Name,
            campaign.Description,
            campaign.EffectiveWindow.Start,
            campaign.EffectiveWindow.End,
            campaign.IsActive,
            campaign.Funding.ToString(),
            campaign.CreatedAt,
            campaign.UpdatedAt);
}
