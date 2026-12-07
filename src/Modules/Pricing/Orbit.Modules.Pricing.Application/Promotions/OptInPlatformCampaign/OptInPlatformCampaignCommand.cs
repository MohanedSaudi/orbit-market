using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Promotions;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Pricing.Application.Promotions.OptInPlatformCampaign;

internal sealed record OptInPlatformCampaignCommand(
    Guid CampaignId,
    Guid StoreId,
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

internal sealed class OptInPlatformCampaignCommandValidator : AbstractValidator<OptInPlatformCampaignCommand>
{
    public OptInPlatformCampaignCommandValidator()
    {
        RuleFor(x => x.CampaignId).NotEmpty();
        RuleFor(x => x.StoreId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(Promotion.MaxNameLength);
        RuleFor(x => x.Stage).NotEmpty();
        RuleFor(x => x.StackingGroup).NotEmpty();
        RuleFor(x => x.EndsAt).GreaterThan(x => x.StartsAt);
        RuleFor(x => x.BudgetCurrencyCode).NotEmpty().Length(3);
        RuleFor(x => x.Rule).NotNull();
    }
}

internal sealed class OptInPlatformCampaignCommandHandler(
    IPromotionRepository promotionRepository,
    IPriceListRepository priceListRepository,
    IVendorsApi vendorsApi,
    TimeProvider timeProvider,
    ILogger<OptInPlatformCampaignCommandHandler> logger) : ICommandHandler<OptInPlatformCampaignCommand, PromotionDto>
{
    public async Task<Result<PromotionDto>> HandleAsync(
        OptInPlatformCampaignCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PricingTelemetry.ActivitySource.StartActivity("pricing.opt_in_platform_campaign");
        activity?.SetTag("orbit.pricing.campaign_id", request.CampaignId);
        activity?.SetTag("orbit.pricing.store_id", request.StoreId);

        Result auth = await PromotionMapper
            .EnsureStoreAuthorizationAsync(vendorsApi, request.StoreId, request.ActorUserId, request.IsAdmin, cancellationToken)
            .ConfigureAwait(false);
        if (auth.IsFailure)
        {
            return auth.Error;
        }

        PlatformCampaignId campaignId = PlatformCampaignId.From(request.CampaignId);
        PlatformCampaign? campaign = await promotionRepository
            .GetPlatformCampaignByIdAsync(campaignId, cancellationToken)
            .ConfigureAwait(false);
        if (campaign is null)
        {
            return PromotionErrors.CampaignNotFound;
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

        var (stage, stackingGroup, window, budget, rule) = configResult.Value;

        Result optInValidation = campaign.ValidateOptIn(window, rule.Funding);
        if (optInValidation.IsFailure)
        {
            return optInValidation.Error;
        }

        bool alreadyOptedIn = await promotionRepository
            .HasStoreOptInForCampaignAsync(campaignId, request.StoreId, cancellationToken)
            .ConfigureAwait(false);
        if (alreadyOptedIn)
        {
            return PromotionErrors.AlreadyOptedIn;
        }

        Result skuScope = await PromotionMapper
            .EnsureStoreSkuScopeAsync(priceListRepository, request.StoreId, rule.TargetSkuIds, cancellationToken)
            .ConfigureAwait(false);
        if (skuScope.IsFailure)
        {
            return skuScope.Error;
        }

        Result<Promotion> created = Promotion.Create(
            request.StoreId,
            request.Name,
            stage,
            stackingGroup,
            request.Priority,
            window,
            budget,
            request.AllowsCouponStacking,
            timeProvider,
            rule,
            campaignId);
        if (created.IsFailure)
        {
            return created.Error;
        }

        promotionRepository.Add(created.Value);
        PricingTelemetry.PromotionsCreated.Add(1, new KeyValuePair<string, object?>("kind", "campaign_opt_in"));
        PricingTelemetry.PromotionCreated(logger, created.Value.Id.Value, request.StoreId, campaignId.Value);

        return Result.Success(PromotionMapper.ToDto(created.Value));
    }
}
