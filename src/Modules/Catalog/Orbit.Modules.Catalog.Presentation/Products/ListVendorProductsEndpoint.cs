using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Products.ListVendorProducts;

namespace Orbit.Modules.Catalog.Presentation.Products;

internal static class ListVendorProductsEndpoint
{
    public static RouteHandlerBuilder MapListVendorProducts(this RouteGroupBuilder group) =>
        group.MapGet("/stores/{storeId:guid}/products", HandleAsync)
            .RequireAuthorization(CatalogPolicies.StoreMember)
            .WithName("ListVendorProducts")
            .Produces<ListVendorProductsResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

    private static async Task<IResult> HandleAsync(
        Guid storeId,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        string? status = null,
        int limit = 20,
        DateTimeOffset? cursorCreatedAt = null,
        Guid? cursorId = null,
        CancellationToken cancellationToken = default)
    {
        if (!CatalogClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return CatalogClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        bool isModeratorOrAdmin = CatalogClaimsHelper.IsModeratorOrAdmin(user);
        Result<ListVendorProductsResponse> result = await dispatcher
            .SendAsync(
                new ListVendorProductsQuery(
                    storeId,
                    actorUserId,
                    isModeratorOrAdmin,
                    status,
                    limit,
                    cursorCreatedAt,
                    cursorId),
                cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Ok(result.Value)
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
    }
}
