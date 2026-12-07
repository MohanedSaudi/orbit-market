using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Promotions;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Pricing.Application.Promotions.CreatePromotion;

internal sealed class CreatePromotionCommandHandler(
    IPromotionRepository promotionRepository,
    IPriceListRepository priceListRepository,
    IVendorsApi vendorsApi,
    TimeProvider timeProvider,
    ILogger<CreatePromotionCommandHandler> logger) : ICommandHandler<CreatePromotionCommand, PromotionDto>
{
    public async Task<Result<PromotionDto>> HandleAsync(
        CreatePromotionCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PricingTelemetry.ActivitySource.StartActivity("pricing.create_promotion");
        activity?.SetTag("orbit.pricing.store_id", request.StoreId);

        Result auth = await PromotionMapper
            .EnsureStoreAuthorizationAsync(vendorsApi, request.StoreId, request.ActorUserId, request.IsAdmin, cancellationToken)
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

        Result skuScope = await PromotionMapper
            .EnsureStoreSkuScopeAsync(priceListRepository, request.StoreId, configResult.Value.Rule.TargetSkuIds, cancellationToken)
            .ConfigureAwait(false);
        if (skuScope.IsFailure)
        {
            return skuScope.Error;
        }

        var (stage, stackingGroup, window, budget, rule) = configResult.Value;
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
            rule);
        if (created.IsFailure)
        {
            return created.Error;
        }

        promotionRepository.Add(created.Value);
        PricingTelemetry.PromotionsCreated.Add(1, new KeyValuePair<string, object?>("kind", "vendor"));
        PricingTelemetry.PromotionCreated(logger, created.Value.Id.Value, request.StoreId, campaignId: null);

        return Result.Success(PromotionMapper.ToDto(created.Value));
    }
}
