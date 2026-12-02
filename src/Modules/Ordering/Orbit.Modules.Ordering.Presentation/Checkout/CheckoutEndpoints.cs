using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Presentation.Idempotency;
using Orbit.BuildingBlocks.Presentation.Security;
using Orbit.Modules.Ordering.Application.Checkout.GetCheckoutStatus;
using Orbit.Modules.Ordering.Application.Checkout.StartCheckout;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Ordering.Presentation.Carts;

namespace Orbit.Modules.Ordering.Presentation.Checkout;

internal sealed record StartCheckoutRequest(
    string PaymentMethod,
    StartCheckoutAddressInput ShippingAddress,
    string? CouponCode = null);

internal static class CheckoutEndpoints
{
    public static RouteGroupBuilder MapCheckoutEndpoints(this RouteGroupBuilder orderingGroup)
    {
        RouteGroupBuilder checkoutGroup = orderingGroup.MapGroup("/checkout");

        // Per AR-04, internal saga commands (AdvanceCheckout, CompensateCheckout) are never exposed over HTTP.
        checkoutGroup.MapPost(string.Empty, StartCheckoutAsync)
            .RequireAuthorization(OrderingPolicies.Authenticated)
            .RequireIdempotencyKey()
            .RequireFailClosedRevocationCheck()
            .WithName("StartCheckout")
            .Produces<StartCheckoutResponse>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        checkoutGroup.MapGet("/{orderGroupId:guid}", GetCheckoutStatusAsync)
            .RequireAuthorization(OrderingPolicies.Authenticated)
            .WithName("GetCheckoutStatus")
            .Produces<CheckoutStatusDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return checkoutGroup;
    }

    private static async Task<IResult> StartCheckoutAsync(
        StartCheckoutRequest request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!OrderingClaimsHelper.TryGetUserId(user, out Guid buyerId))
        {
            return OrderingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        string idempotencyKey = httpContext.GetRequiredIdempotencyKey();
        bool? emailVerifiedClaim = TryReadEmailVerifiedClaim(user);

        Result<StartCheckoutResponse> result = await dispatcher
            .SendAsync(
                new StartCheckoutCommand(
                    buyerId,
                    emailVerifiedClaim,
                    idempotencyKey,
                    request.PaymentMethod,
                    request.ShippingAddress,
                    request.CouponCode),
                cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Accepted($"/api/v1/ordering/checkout/{result.Value.OrderGroupId}", result.Value)
            : result.ToIdempotentProblemResult(httpContext);
    }

    private static async Task<IResult> GetCheckoutStatusAsync(
        Guid orderGroupId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!OrderingClaimsHelper.TryGetUserId(user, out Guid buyerId))
        {
            return OrderingClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        Result<CheckoutStatusDto> result = await dispatcher
            .SendAsync(new GetCheckoutStatusQuery(buyerId, orderGroupId), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(result.Value)
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
    }

    private static bool? TryReadEmailVerifiedClaim(ClaimsPrincipal user)
    {
        string? raw = user.FindFirst("email_verified")?.Value;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return bool.TryParse(raw.Trim(), out bool parsed) ? parsed : null;
    }
}
