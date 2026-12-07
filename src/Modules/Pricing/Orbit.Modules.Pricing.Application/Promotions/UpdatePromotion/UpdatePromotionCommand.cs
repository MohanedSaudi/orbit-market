using System.Diagnostics;

using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Promotions;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Pricing.Application.Promotions.UpdatePromotion;

internal sealed record UpdatePromotionCommand(
    Guid PromotionId,
    Guid ActorUserId,
    bool IsAdmin,
    string Name,
    string Stage,
    string StackingGroup,
    int Priority,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    long? TotalBudgetMinorUnits,
    string BudgetCurrencyCode,
    bool AllowsCouponStacking,
    PromotionRuleDto Rule) : ICommand<PromotionDto>;

internal sealed class UpdatePromotionCommandValidator : AbstractValidator<UpdatePromotionCommand>
{
    public UpdatePromotionCommandValidator()
    {
        RuleFor(x => x.PromotionId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(Promotion.MaxNameLength);
        RuleFor(x => x.Stage).NotEmpty();
        RuleFor(x => x.StackingGroup).NotEmpty();
        RuleFor(x => x.EndsAt).GreaterThan(x => x.StartsAt);
        RuleFor(x => x.BudgetCurrencyCode).NotEmpty().Length(3);
        RuleFor(x => x.Rule).NotNull();
    }
}

internal sealed class UpdatePromotionCommandHandler(
    IPromotionRepository promotionRepository,
    IPriceListRepository priceListRepository,
    IVendorsApi vendorsApi,
    TimeProvider timeProvider) : ICommandHandler<UpdatePromotionCommand, PromotionDto>
{
    public async Task<Result<PromotionDto>> HandleAsync(
        UpdatePromotionCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PricingTelemetry.ActivitySource.StartActivity("pricing.update_promotion");
        activity?.SetTag("orbit.pricing.promotion_id", request.PromotionId);

        Promotion? promotion = await promotionRepository
            .GetByIdAsync(PromotionId.From(request.PromotionId), cancellationToken)
            .ConfigureAwait(false);
        if (promotion is null)
        {
            return PromotionErrors.NotFound;
        }

        Result auth = await PromotionMapper
            .EnsureStoreAuthorizationAsync(vendorsApi, promotion.StoreId, request.ActorUserId, request.IsAdmin, cancellationToken)
            .ConfigureAwait(false);
        if (auth.IsFailure)
        {
            return auth.Error;
        }

        var configResult = PromotionMapper.BuildConfiguration(
            request.Stage,
            request.StackingGroup,
            request.StartsAt,
            request.EndsAt,
            request.TotalBudgetMinorUnits,
            request.BudgetCurrencyCode,
            request.Rule);
        if (configResult.IsFailure)
        {
            return configResult.Error;
        }

        if (promotion.CampaignId is not null)
        {
            PlatformCampaign? campaign = await promotionRepository
                .GetPlatformCampaignByIdAsync(promotion.CampaignId, cancellationToken)
                .ConfigureAwait(false);
            if (campaign is null)
            {
                return PromotionErrors.CampaignNotFound;
            }

            Result optInCheck = campaign.ValidateOptIn(configResult.Value.Window, configResult.Value.Rule.Funding);
            if (optInCheck.IsFailure)
            {
                return optInCheck.Error;
            }
        }

        Result skuScope = await PromotionMapper
            .EnsureStoreSkuScopeAsync(priceListRepository, promotion.StoreId, configResult.Value.Rule.TargetSkuIds, cancellationToken)
            .ConfigureAwait(false);
        if (skuScope.IsFailure)
        {
            return skuScope.Error;
        }

        var (stage, stackingGroup, window, budget, rule) = configResult.Value;
        Result updated = promotion.Update(
            request.Name,
            stage,
            stackingGroup,
            request.Priority,
            window,
            budget,
            rule,
            request.AllowsCouponStacking,
            timeProvider);
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        return Result.Success(PromotionMapper.ToDto(promotion));
    }
}
