using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Campaigns.CreateCampaign;
using Orbit.Modules.Ads.Application.Campaigns.GetStoreCampaigns;
using Orbit.Modules.Ads.Application.Campaigns.SetCampaignStatus;
using Orbit.Modules.Ads.Application.Campaigns.UpdateCampaignControls;
using Orbit.Modules.Ads.Contracts.Dtos;

namespace Orbit.Modules.Ads.Presentation.Campaigns;

internal sealed record CreateCampaignRequest(
    string Name,
    long MaxCpcMinorUnits,
    long DailyBudgetLimitMinorUnits,
    string CurrencyCode,
    Guid? TargetProductId = null,
    DateTimeOffset? ScheduleStartsAt = null,
    DateTimeOffset? ScheduleEndsAt = null,
    IReadOnlyList<Guid>? CategoryIds = null,
    IReadOnlyList<string>? Keywords = null);

internal sealed record UpdateCampaignControlsRequest(
    long MaxCpcMinorUnits,
    long DailyBudgetLimitMinorUnits);

internal sealed record SetCampaignStatusRequest(
    string Status,
    string? Reason = null);

internal static class CampaignEndpoints
{
    public static RouteGroupBuilder MapCampaignEndpoints(this RouteGroupBuilder adsGroup)
    {
        ArgumentNullException.ThrowIfNull(adsGroup);

        adsGroup.MapGet("/stores/{storeId:guid}/campaigns", GetStoreCampaignsAsync)
            .RequireAuthorization(AdsPolicies.Authenticated)
            .WithName("GetStoreCampaigns")
            .Produces<IReadOnlyList<CampaignPerformanceDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        adsGroup.MapPost("/stores/{storeId:guid}/campaigns", CreateCampaignAsync)
            .RequireAuthorization(AdsPolicies.Authenticated)
            .WithName("CreateCampaign")
            .Produces<CampaignPerformanceDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        adsGroup.MapPut("/stores/{storeId:guid}/campaigns/{campaignId:guid}/controls", UpdateCampaignControlsAsync)
            .RequireAuthorization(AdsPolicies.Authenticated)
            .WithName("UpdateCampaignControls")
            .Produces<CampaignPerformanceDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        adsGroup.MapPost("/stores/{storeId:guid}/campaigns/{campaignId:guid}/status", SetCampaignStatusAsync)
            .RequireAuthorization(AdsPolicies.Authenticated)
            .WithName("SetCampaignStatus")
            .Produces<CampaignPerformanceDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return adsGroup;
    }

    private static async Task<IResult> GetStoreCampaignsAsync(
        Guid storeId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? authFailure = await AdsClaimsHelper
            .AuthorizeStoreAccessAsync(storeId, user, httpContext, cancellationToken)
            .ConfigureAwait(false);
        if (authFailure is not null)
        {
            return authFailure;
        }

        Result<IReadOnlyList<CampaignPerformanceDto>> result = await dispatcher
            .SendAsync(new GetStoreCampaignsQuery(storeId), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(result.Value)
            : AdsClaimsHelper.ToProblemResult(result.Error, httpContext);
    }

    private static async Task<IResult> CreateCampaignAsync(
        Guid storeId,
        CreateCampaignRequest? request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? authFailure = await AdsClaimsHelper
            .AuthorizeStoreAccessAsync(storeId, user, httpContext, cancellationToken)
            .ConfigureAwait(false);
        if (authFailure is not null)
        {
            return authFailure;
        }

        CreateCampaignCommand command = new(
            storeId,
            request?.Name ?? string.Empty,
            request?.MaxCpcMinorUnits ?? 0,
            request?.DailyBudgetLimitMinorUnits ?? 0,
            request?.CurrencyCode ?? string.Empty,
            request?.TargetProductId,
            request?.ScheduleStartsAt,
            request?.ScheduleEndsAt,
            request?.CategoryIds,
            request?.Keywords);

        Result<CampaignDto> result = await dispatcher
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            return AdsClaimsHelper.ToProblemResult(result.Error, httpContext);
        }

        CampaignPerformanceDto performance = ToPerformanceDto(result.Value);
        return Results.Created(
            $"{AdsEndpoints.RoutePrefix}/stores/{storeId:D}/campaigns/{performance.CampaignId:D}",
            performance);
    }

    private static async Task<IResult> UpdateCampaignControlsAsync(
        Guid storeId,
        Guid campaignId,
        UpdateCampaignControlsRequest? request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? authFailure = await AdsClaimsHelper
            .AuthorizeStoreAccessAsync(storeId, user, httpContext, cancellationToken)
            .ConfigureAwait(false);
        if (authFailure is not null)
        {
            return authFailure;
        }

        UpdateCampaignControlsCommand command = new(
            storeId,
            campaignId,
            request?.MaxCpcMinorUnits ?? 0,
            request?.DailyBudgetLimitMinorUnits ?? 0);

        Result<CampaignDto> result = await dispatcher
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(ToPerformanceDto(result.Value))
            : AdsClaimsHelper.ToProblemResult(result.Error, httpContext);
    }

    private static async Task<IResult> SetCampaignStatusAsync(
        Guid storeId,
        Guid campaignId,
        SetCampaignStatusRequest? request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        IResult? authFailure = await AdsClaimsHelper
            .AuthorizeStoreAccessAsync(storeId, user, httpContext, cancellationToken)
            .ConfigureAwait(false);
        if (authFailure is not null)
        {
            return authFailure;
        }

        SetCampaignStatusCommand command = new(
            storeId,
            campaignId,
            request?.Status ?? string.Empty,
            request?.Reason);

        Result<CampaignDto> result = await dispatcher
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(ToPerformanceDto(result.Value))
            : AdsClaimsHelper.ToProblemResult(result.Error, httpContext);
    }

    private static CampaignPerformanceDto ToPerformanceDto(CampaignDto dto) => new(
        dto.CampaignId,
        dto.StoreId,
        dto.Name,
        dto.Status,
        dto.MaxCpcMinorUnits,
        dto.DailyBudgetLimitMinorUnits,
        dto.DailyBudgetSpentMinorUnits,
        dto.CurrencyCode,
        dto.BudgetDate,
        dto.ScheduleStartsAt,
        dto.ScheduleEndsAt);
}
