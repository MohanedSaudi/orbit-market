using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Products.UpdateProduct;

namespace Orbit.Modules.Catalog.Presentation.Products;

internal static class UpdateProductEndpoint
{
    public static RouteHandlerBuilder MapUpdateProduct(this RouteGroupBuilder group) =>
        group.MapPut("/products/{productId:guid}", HandleAsync)
            .RequireAuthorization(CatalogPolicies.Authenticated)
            .WithName("UpdateProduct")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<IResult> HandleAsync(
        Guid productId,
        UpdateProductRequest request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!CatalogClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return CatalogClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        IReadOnlyList<ProductVariantUpdateInput>? variants = request.Variants is null
            ? null
            : [
                .. request.Variants.Select(static v => new ProductVariantUpdateInput(
                    v.VariantId,
                    v.Sku,
                    v.TitleAr,
                    v.TitleEn,
                    v.Attributes)),
            ];

        Result result = await dispatcher
            .SendAsync(
                new UpdateProductCommand(
                    productId,
                    actorUserId,
                    request.CategoryId,
                    request.TitleAr,
                    request.TitleEn,
                    request.Slug,
                    request.DescriptionAr,
                    request.DescriptionEn,
                    request.Brand,
                    request.Attributes,
                    variants),
                cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.NoContent()
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
    }
}
