using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Carts;
using Orbit.Modules.Ordering.Application.Carts.AddCartItem;
using Orbit.Modules.Ordering.Application.Carts.ChangeCartItemQuantity;
using Orbit.Modules.Ordering.Application.Carts.GetCart;
using Orbit.Modules.Ordering.Application.Carts.MergeCart;
using Orbit.Modules.Ordering.Application.Carts.RemoveCartItem;

namespace Orbit.Modules.Ordering.Presentation.Carts;

internal sealed record AddCartItemRequest(Guid SkuId, Guid StoreId, int Quantity);

internal sealed record ChangeCartItemQuantityRequest(int Quantity);

internal static class CartEndpoints
{
    public static RouteGroupBuilder MapCartEndpoints(this RouteGroupBuilder orderingGroup)
    {
        RouteGroupBuilder cartGroup = orderingGroup.MapGroup("/cart");

        cartGroup.MapGet(string.Empty, GetCartAsync)
            .RequireAuthorization(OrderingPolicies.GuestOrBuyer)
            .WithName("GetCart")
            .Produces<CartResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        cartGroup.MapPost("/items", AddCartItemAsync)
            .RequireAuthorization(OrderingPolicies.GuestOrBuyer)
            .WithName("AddCartItem")
            .Produces<CartResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        cartGroup.MapPut("/items/{skuId:guid}", ChangeCartItemQuantityAsync)
            .RequireAuthorization(OrderingPolicies.GuestOrBuyer)
            .WithName("ChangeCartItemQuantity")
            .Produces<CartResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        cartGroup.MapDelete("/items/{skuId:guid}", RemoveCartItemAsync)
            .RequireAuthorization(OrderingPolicies.GuestOrBuyer)
            .WithName("RemoveCartItem")
            .Produces<CartResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        cartGroup.MapPost("/merge", MergeCartAsync)
            .RequireAuthorization(OrderingPolicies.Authenticated)
            .WithName("MergeCart")
            .Produces<CartResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return cartGroup;
    }

    private static async Task<IResult> GetCartAsync(
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        (Guid? buyerId, string? guestToken) = ResolveExistingOwner(user, httpContext.Request);
        Result<CartResponse> result = await dispatcher
            .SendAsync(new GetCartQuery(buyerId, guestToken), cancellationToken)
            .ConfigureAwait(false);

        return ToHttpResult(result, httpContext);
    }

    private static async Task<IResult> AddCartItemAsync(
        AddCartItemRequest request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        Guid? buyerId = null;
        string? guestToken = null;
        bool issuedGuestCookie = false;

        if (user.Identity?.IsAuthenticated == true)
        {
            if (!OrderingClaimsHelper.TryGetUserId(user, out Guid resolvedBuyerId))
            {
                return OrderingClaimsHelper.UnauthenticatedProblem(httpContext);
            }

            buyerId = resolvedBuyerId;
        }
        else if (GuestCartCookieHelper.TryReadGuestToken(httpContext.Request, out string existingGuest))
        {
            guestToken = existingGuest;
        }
        else
        {
            guestToken = GuestCartCookieHelper.GenerateGuestToken();
            issuedGuestCookie = true;
        }

        Result<CartResponse> result = await dispatcher
            .SendAsync(
                new AddCartItemCommand(buyerId, guestToken, request.SkuId, request.StoreId, request.Quantity),
                cancellationToken)
            .ConfigureAwait(false);

        if (result.IsSuccess && guestToken is not null && (issuedGuestCookie || result.Value.ExpiresAt.HasValue))
        {
            GuestCartCookieHelper.WriteGuestCookie(httpContext, guestToken, result.Value.ExpiresAt);
        }

        return ToHttpResult(result, httpContext);
    }

    private static async Task<IResult> ChangeCartItemQuantityAsync(
        Guid skuId,
        ChangeCartItemQuantityRequest request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (user.Identity?.IsAuthenticated == true && !OrderingClaimsHelper.TryGetUserId(user, out _))
        {
            return OrderingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        (Guid? buyerId, string? guestToken) = ResolveExistingOwner(user, httpContext.Request);
        if (buyerId is null && guestToken is null)
        {
            return ToProblem(
                Error.NotFound("Cart.ItemNotFound", "The requested SKU is not in the cart."),
                httpContext);
        }

        Result<CartResponse> result = await dispatcher
            .SendAsync(new ChangeCartItemQuantityCommand(buyerId, guestToken, skuId, request.Quantity), cancellationToken)
            .ConfigureAwait(false);

        return ToHttpResult(result, httpContext);
    }

    private static async Task<IResult> RemoveCartItemAsync(
        Guid skuId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (user.Identity?.IsAuthenticated == true && !OrderingClaimsHelper.TryGetUserId(user, out _))
        {
            return OrderingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        (Guid? buyerId, string? guestToken) = ResolveExistingOwner(user, httpContext.Request);
        if (buyerId is null && guestToken is null)
        {
            return ToProblem(
                Error.NotFound("Cart.ItemNotFound", "The requested SKU is not in the cart."),
                httpContext);
        }

        Result<CartResponse> result = await dispatcher
            .SendAsync(new RemoveCartItemCommand(buyerId, guestToken, skuId), cancellationToken)
            .ConfigureAwait(false);

        return ToHttpResult(result, httpContext);
    }

    private static async Task<IResult> MergeCartAsync(
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!OrderingClaimsHelper.TryGetUserId(user, out Guid buyerId))
        {
            return OrderingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        bool hasGuestCookie = GuestCartCookieHelper.TryReadGuestToken(httpContext.Request, out string guestToken);
        Result<CartResponse> result = await dispatcher
            .SendAsync(new MergeCartCommand(buyerId, hasGuestCookie ? guestToken : null), cancellationToken)
            .ConfigureAwait(false);

        if (result.IsSuccess && hasGuestCookie)
        {
            GuestCartCookieHelper.DeleteGuestCookie(httpContext);
        }

        return ToHttpResult(result, httpContext);
    }

    private static (Guid? BuyerId, string? GuestToken) ResolveExistingOwner(
        ClaimsPrincipal user,
        HttpRequest request)
    {
        if (user.Identity?.IsAuthenticated == true && OrderingClaimsHelper.TryGetUserId(user, out Guid buyerId))
        {
            return (buyerId, null);
        }

        return GuestCartCookieHelper.TryReadGuestToken(request, out string guestToken)
            ? (null, guestToken)
            : (null, null);
    }

    private static IResult ToHttpResult(Result<CartResponse> result, HttpContext httpContext) =>
        result.IsSuccess
            ? Results.Ok(result.Value)
            : ToProblem(result.Error, httpContext);

    private static IResult ToProblem(Error error, HttpContext httpContext) =>
        Results.Problem(ProblemDetailsMapper.ToProblemDetails(
            error,
            traceId: httpContext.TraceIdentifier,
            instance: httpContext.Request.Path));
}
