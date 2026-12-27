using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Presentation.Idempotency;
using Orbit.BuildingBlocks.Presentation.Security;
using Orbit.Modules.Ads.Application.Wallet.GetAdWalletOverview;
using Orbit.Modules.Ads.Application.Wallet.TopUpAdWallet;
using Orbit.Modules.Ads.Application.Wallet.TransferFromSalesBalance;
using Orbit.Modules.Ads.Contracts.Dtos;

namespace Orbit.Modules.Ads.Presentation.Wallet;

internal sealed record TopUpAdWalletRequest(
    long AmountMinorUnits,
    string CurrencyCode,
    string PaymentMethod);

internal sealed record TransferFromSalesBalanceRequest(
    long AmountMinorUnits,
    string CurrencyCode);

internal static class WalletEndpoints
{
    public static RouteGroupBuilder MapWalletEndpoints(this RouteGroupBuilder adsGroup)
    {
        ArgumentNullException.ThrowIfNull(adsGroup);

        adsGroup.MapGet("/stores/{storeId:guid}/wallet", GetWalletOverviewAsync)
            .RequireAuthorization(AdsPolicies.Authenticated)
            .WithName("GetAdWalletOverview")
            .Produces<AdWalletOverviewDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        adsGroup.MapPost("/stores/{storeId:guid}/wallet/top-ups", TopUpWalletAsync)
            .RequireAuthorization(AdsPolicies.Authenticated)
            .RequireIdempotencyKey()
            .RequireFailClosedRevocationCheck()
            .WithName("TopUpAdWallet")
            .Produces<TopUpAdWalletResult>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        adsGroup.MapPost("/stores/{storeId:guid}/wallet/transfers", TransferFromSalesBalanceAsync)
            .RequireAuthorization(AdsPolicies.Authenticated)
            .RequireIdempotencyKey()
            .RequireFailClosedRevocationCheck()
            .WithName("TransferFromSalesBalance")
            .Produces<TransferFromSalesBalanceResult>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        return adsGroup;
    }

    private static async Task<IResult> GetWalletOverviewAsync(
        Guid storeId,
        [FromQuery(Name = "entryLimit")] int? entryLimit,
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

        Result<AdWalletOverviewDto> result = await dispatcher
            .SendAsync(new GetAdWalletOverviewQuery(storeId, entryLimit ?? 25), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(result.Value)
            : AdsClaimsHelper.ToProblemResult(result.Error, httpContext);
    }

    private static async Task<IResult> TopUpWalletAsync(
        Guid storeId,
        TopUpAdWalletRequest? request,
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

        string idempotencyKey = httpContext.GetRequiredIdempotencyKey();
        TopUpAdWalletCommand command = new(
            storeId,
            request?.AmountMinorUnits ?? 0,
            request?.CurrencyCode ?? string.Empty,
            request?.PaymentMethod ?? string.Empty,
            idempotencyKey);

        Result<TopUpAdWalletResult> result = await dispatcher
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(result.Value)
            : result.ToIdempotentProblemResult(httpContext);
    }

    private static async Task<IResult> TransferFromSalesBalanceAsync(
        Guid storeId,
        TransferFromSalesBalanceRequest? request,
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

        string idempotencyKey = httpContext.GetRequiredIdempotencyKey();
        TransferFromSalesBalanceCommand command = new(
            storeId,
            request?.AmountMinorUnits ?? 0,
            request?.CurrencyCode ?? string.Empty,
            idempotencyKey);

        Result<TransferFromSalesBalanceResult> result = await dispatcher
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(result.Value)
            : result.ToIdempotentProblemResult(httpContext);
    }
}
