using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Coupons.CreateCoupon;
using Orbit.Modules.Pricing.Application.Coupons.GetCoupon;
using Orbit.Modules.Pricing.Application.Coupons.ListCoupons;
using Orbit.Modules.Pricing.Application.Coupons.SetCouponStatus;
using Orbit.Modules.Pricing.Application.Coupons.UpdateCoupon;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Pricing.Presentation.Coupons;

internal static class CouponEndpoints
{
    public static RouteGroupBuilder MapCouponEndpoints(this RouteGroupBuilder group)
    {
        group.MapPost("/coupons", CreateCouponAsync)
            .RequireAuthorization(PricingPolicies.Authenticated)
            .WithName("CreateCoupon")
            .Produces<CouponDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/coupons", ListCouponsAsync)
            .RequireAuthorization(PricingPolicies.Authenticated)
            .WithName("ListCoupons")
            .Produces<IReadOnlyList<CouponDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/coupons/{couponId:guid}", GetCouponAsync)
            .RequireAuthorization(PricingPolicies.Authenticated)
            .WithName("GetCoupon")
            .Produces<CouponDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/coupons/{couponId:guid}", UpdateCouponAsync)
            .RequireAuthorization(PricingPolicies.Authenticated)
            .WithName("UpdateCoupon")
            .Produces<CouponDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/coupons/{couponId:guid}/activate", ActivateCouponAsync)
            .RequireAuthorization(PricingPolicies.Authenticated)
            .WithName("ActivateCoupon")
            .Produces<CouponDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/coupons/{couponId:guid}/deactivate", DeactivateCouponAsync)
            .RequireAuthorization(PricingPolicies.Authenticated)
            .WithName("DeactivateCoupon")
            .Produces<CouponDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return group;
    }

    private static async Task<IResult> CreateCouponAsync(
        CreateCouponRequest request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!PricingClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return PricingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<CouponDto> result = await dispatcher
            .SendAsync(
                new CreateCouponCommand(
                    request.StoreId,
                    actorUserId,
                    PricingClaimsHelper.IsAdmin(user),
                    request.Code,
                    request.DiscountKind,
                    request.Percentage,
                    request.FixedAmountMinorUnits,
                    request.MaxDiscountMinorUnits,
                    request.MinimumBasketMinorUnits,
                    request.CurrencyCode,
                    request.GlobalCap,
                    request.PerUserLimit,
                    request.StartsAt,
                    request.EndsAt,
                    request.IsStackable,
                    request.AllowFlashSaleItems),
                cancellationToken)
            .ConfigureAwait(false);

        return PricingClaimsHelper.ToHttpResult(
            result,
            httpContext,
            dto => Results.Created($"/api/v1/pricing/coupons/{dto.CouponId}", dto));
    }

    private static async Task<IResult> ListCouponsAsync(
        Guid? storeId,
        bool? activeOnly,
        int? limit,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!PricingClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return PricingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<IReadOnlyList<CouponDto>> result = await dispatcher
            .SendAsync(
                new ListCouponsQuery(storeId, activeOnly ?? true, limit ?? 50, actorUserId, PricingClaimsHelper.IsAdmin(user)),
                cancellationToken)
            .ConfigureAwait(false);

        return PricingClaimsHelper.ToHttpResult(result, httpContext);
    }

    private static async Task<IResult> GetCouponAsync(
        Guid couponId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!PricingClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return PricingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<CouponDto> result = await dispatcher
            .SendAsync(new GetCouponQuery(couponId, actorUserId, PricingClaimsHelper.IsAdmin(user)), cancellationToken)
            .ConfigureAwait(false);

        return PricingClaimsHelper.ToHttpResult(result, httpContext);
    }

    private static async Task<IResult> UpdateCouponAsync(
        Guid couponId,
        UpdateCouponRequest request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!PricingClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return PricingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<CouponDto> result = await dispatcher
            .SendAsync(
                new UpdateCouponCommand(
                    couponId,
                    actorUserId,
                    PricingClaimsHelper.IsAdmin(user),
                    request.Percentage,
                    request.FixedAmountMinorUnits,
                    request.MaxDiscountMinorUnits,
                    request.MinimumBasketMinorUnits,
                    request.CurrencyCode,
                    request.GlobalCap,
                    request.PerUserLimit,
                    request.StartsAt,
                    request.EndsAt,
                    request.IsStackable,
                    request.AllowFlashSaleItems),
                cancellationToken)
            .ConfigureAwait(false);

        return PricingClaimsHelper.ToHttpResult(result, httpContext);
    }

    private static Task<IResult> ActivateCouponAsync(
        Guid couponId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken) =>
        SetCouponStatusAsync(couponId, activate: true, user, dispatcher, httpContext, cancellationToken);

    private static Task<IResult> DeactivateCouponAsync(
        Guid couponId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken) =>
        SetCouponStatusAsync(couponId, activate: false, user, dispatcher, httpContext, cancellationToken);

    private static async Task<IResult> SetCouponStatusAsync(
        Guid couponId,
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

        Result<CouponDto> result = await dispatcher
            .SendAsync(
                new SetCouponStatusCommand(couponId, actorUserId, PricingClaimsHelper.IsAdmin(user), activate),
                cancellationToken)
            .ConfigureAwait(false);

        return PricingClaimsHelper.ToHttpResult(result, httpContext);
    }
}
