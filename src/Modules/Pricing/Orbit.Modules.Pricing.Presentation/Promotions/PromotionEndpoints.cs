using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Promotions.CreatePlatformCampaign;
using Orbit.Modules.Pricing.Application.Promotions.CreatePromotion;
using Orbit.Modules.Pricing.Application.Promotions.GetPromotion;
using Orbit.Modules.Pricing.Application.Promotions.ListActivePromotions;
using Orbit.Modules.Pricing.Application.Promotions.ListPlatformCampaigns;
using Orbit.Modules.Pricing.Application.Promotions.OptInPlatformCampaign;
using Orbit.Modules.Pricing.Application.Promotions.SetPlatformCampaignStatus;
using Orbit.Modules.Pricing.Application.Promotions.SetPromotionStatus;
using Orbit.Modules.Pricing.Application.Promotions.UpdatePromotion;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Pricing.Presentation.Promotions;

internal static class PromotionEndpoints
{
    public static RouteGroupBuilder MapPromotionEndpoints(this RouteGroupBuilder group)
    {
        group.MapPost("/promotions", CreatePromotionAsync)
            .RequireAuthorization(PricingPolicies.Authenticated)
            .WithName("CreatePromotion")
            .Produces<PromotionDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/promotions", ListPromotionsAsync)
            .RequireAuthorization(PricingPolicies.PublicRead)
            .WithName("ListPromotions")
            .Produces<IReadOnlyList<PromotionDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/promotions/{promotionId:guid}", GetPromotionAsync)
            .RequireAuthorization(PricingPolicies.Authenticated)
            .WithName("GetPromotion")
            .Produces<PromotionDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/promotions/{promotionId:guid}", UpdatePromotionAsync)
            .RequireAuthorization(PricingPolicies.Authenticated)
            .WithName("UpdatePromotion")
            .Produces<PromotionDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/promotions/{promotionId:guid}/activate", ActivatePromotionAsync)
            .RequireAuthorization(PricingPolicies.Authenticated)
            .WithName("ActivatePromotion")
            .Produces<PromotionDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/promotions/{promotionId:guid}/deactivate", DeactivatePromotionAsync)
            .RequireAuthorization(PricingPolicies.Authenticated)
            .WithName("DeactivatePromotion")
            .Produces<PromotionDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/campaigns", CreateCampaignAsync)
            .RequireAuthorization(PricingPolicies.AdminOnly)
            .WithName("CreatePlatformCampaign")
            .Produces<PlatformCampaignDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/campaigns", ListCampaignsAsync)
            .RequireAuthorization(PricingPolicies.Authenticated)
            .WithName("ListPlatformCampaigns")
            .Produces<IReadOnlyList<PlatformCampaignDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapPost("/campaigns/{campaignId:guid}/activate", ActivateCampaignAsync)
            .RequireAuthorization(PricingPolicies.AdminOnly)
            .WithName("ActivatePlatformCampaign")
            .Produces<PlatformCampaignDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/campaigns/{campaignId:guid}/deactivate", DeactivateCampaignAsync)
            .RequireAuthorization(PricingPolicies.AdminOnly)
            .WithName("DeactivatePlatformCampaign")
            .Produces<PlatformCampaignDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/campaigns/{campaignId:guid}/opt-in", OptInCampaignAsync)
            .RequireAuthorization(PricingPolicies.Authenticated)
            .WithName("OptInPlatformCampaign")
            .Produces<PromotionDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return group;
    }

    private static async Task<IResult> CreatePromotionAsync(
        CreatePromotionRequest request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!PricingClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return PricingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<PromotionDto> result = await dispatcher
            .SendAsync(
                new CreatePromotionCommand(
                    request.StoreId,
                    actorUserId,
                    PricingClaimsHelper.IsAdmin(user),
                    request.Name,
                    request.Stage,
                    request.StackingGroup,
                    request.Priority,
                    request.StartsAt,
                    request.EndsAt,
                    request.TotalBudgetMinorUnits,
                    request.BudgetCurrencyCode,
                    request.AllowsCouponStacking,
                    request.Rule),
                cancellationToken)
            .ConfigureAwait(false);

        return PricingClaimsHelper.ToHttpResult(
            result,
            httpContext,
            dto => Results.Created($"/api/v1/pricing/promotions/{dto.PromotionId}", dto));
    }

    private static async Task<IResult> ListPromotionsAsync(
        Guid? storeId,
        bool? activeOnly,
        int? limit,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        bool effectiveActiveOnly = activeOnly ?? true;
        Guid actorUserId = default;
        if (!effectiveActiveOnly)
        {
            if (user.Identity?.IsAuthenticated != true || !PricingClaimsHelper.TryGetUserId(user, out actorUserId))
            {
                return PricingClaimsHelper.UnauthenticatedProblem(httpContext);
            }
        }

        Result<IReadOnlyList<PromotionDto>> result = await dispatcher
            .SendAsync(
                new ListActivePromotionsQuery(storeId, effectiveActiveOnly, limit ?? 50, actorUserId, PricingClaimsHelper.IsAdmin(user)),
                cancellationToken)
            .ConfigureAwait(false);

        return PricingClaimsHelper.ToHttpResult(result, httpContext);
    }

    private static async Task<IResult> GetPromotionAsync(
        Guid promotionId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!PricingClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return PricingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<PromotionDto> result = await dispatcher
            .SendAsync(new GetPromotionQuery(promotionId, actorUserId, PricingClaimsHelper.IsAdmin(user)), cancellationToken)
            .ConfigureAwait(false);

        return PricingClaimsHelper.ToHttpResult(result, httpContext);
    }

    private static async Task<IResult> UpdatePromotionAsync(
        Guid promotionId,
        UpdatePromotionRequest request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!PricingClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return PricingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<PromotionDto> result = await dispatcher
            .SendAsync(
                new UpdatePromotionCommand(
                    promotionId,
                    actorUserId,
                    PricingClaimsHelper.IsAdmin(user),
                    request.Name,
                    request.Stage,
                    request.StackingGroup,
                    request.Priority,
                    request.StartsAt,
                    request.EndsAt,
                    request.TotalBudgetMinorUnits,
                    request.BudgetCurrencyCode,
                    request.AllowsCouponStacking,
                    request.Rule),
                cancellationToken)
            .ConfigureAwait(false);

        return PricingClaimsHelper.ToHttpResult(result, httpContext);
    }

    private static Task<IResult> ActivatePromotionAsync(
        Guid promotionId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken) =>
        SetPromotionStatusAsync(promotionId, activate: true, user, dispatcher, httpContext, cancellationToken);

    private static Task<IResult> DeactivatePromotionAsync(
        Guid promotionId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken) =>
        SetPromotionStatusAsync(promotionId, activate: false, user, dispatcher, httpContext, cancellationToken);

    private static async Task<IResult> SetPromotionStatusAsync(
        Guid promotionId,
        bool activate,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!PricingClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return PricingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<PromotionDto> result = await dispatcher
            .SendAsync(
                new SetPromotionStatusCommand(promotionId, actorUserId, PricingClaimsHelper.IsAdmin(user), activate),
                cancellationToken)
            .ConfigureAwait(false);

        return PricingClaimsHelper.ToHttpResult(result, httpContext);
    }

    private static async Task<IResult> CreateCampaignAsync(
        CreatePlatformCampaignRequest request,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        Result<PlatformCampaignDto> result = await dispatcher
            .SendAsync(
                new CreatePlatformCampaignCommand(
                    request.Name,
                    request.Description,
                    request.StartsAt,
                    request.EndsAt,
                    request.Funding),
                cancellationToken)
            .ConfigureAwait(false);

        return PricingClaimsHelper.ToHttpResult(
            result,
            httpContext,
            dto => Results.Created($"/api/v1/pricing/campaigns/{dto.CampaignId}", dto));
    }

    private static async Task<IResult> ListCampaignsAsync(
        bool? activeOnly,
        int? limit,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        Result<IReadOnlyList<PlatformCampaignDto>> result = await dispatcher
            .SendAsync(new ListPlatformCampaignsQuery(activeOnly ?? true, limit ?? 50), cancellationToken)
            .ConfigureAwait(false);

        return PricingClaimsHelper.ToHttpResult(result, httpContext);
    }

    private static Task<IResult> ActivateCampaignAsync(
        Guid campaignId,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken) =>
        SetCampaignStatusAsync(campaignId, activate: true, dispatcher, httpContext, cancellationToken);

    private static Task<IResult> DeactivateCampaignAsync(
        Guid campaignId,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken) =>
        SetCampaignStatusAsync(campaignId, activate: false, dispatcher, httpContext, cancellationToken);

    private static async Task<IResult> SetCampaignStatusAsync(
        Guid campaignId,
        bool activate,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        Result<PlatformCampaignDto> result = await dispatcher
            .SendAsync(new SetPlatformCampaignStatusCommand(campaignId, activate), cancellationToken)
            .ConfigureAwait(false);

        return PricingClaimsHelper.ToHttpResult(result, httpContext);
    }

    private static async Task<IResult> OptInCampaignAsync(
        Guid campaignId,
        OptInPlatformCampaignRequest request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!PricingClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return PricingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<PromotionDto> result = await dispatcher
            .SendAsync(
                new OptInPlatformCampaignCommand(
                    campaignId,
                    request.StoreId,
                    actorUserId,
                    PricingClaimsHelper.IsAdmin(user),
                    request.Name,
                    request.Stage,
                    request.StackingGroup,
                    request.Priority,
                    request.StartsAt,
                    request.EndsAt,
                    request.TotalBudgetMinorUnits,
                    request.BudgetCurrencyCode,
                    request.AllowsCouponStacking,
                    request.Rule),
                cancellationToken)
            .ConfigureAwait(false);

        return PricingClaimsHelper.ToHttpResult(
            result,
            httpContext,
            dto => Results.Created($"/api/v1/pricing/promotions/{dto.PromotionId}", dto));
    }
}
