using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Products.CreateProductDraft;
using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Presentation.Products;

internal static class CreateProductDraftEndpoint
{
    public static RouteHandlerBuilder MapCreateProductDraft(this RouteGroupBuilder group) =>
        group.MapPost("/stores/{storeId:guid}/products", HandleAsync)
            .RequireAuthorization(CatalogPolicies.StoreMember)
            .WithName("CreateProductDraft")
            .Produces<ProductSummaryDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<IResult> HandleAsync(
        Guid storeId,
        CreateProductDraftRequest request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!CatalogClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return CatalogClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        IReadOnlyList<ProductVariantInput>? variants = request.Variants is null
            ? null
            : [
                .. request.Variants.Select(static v => new ProductVariantInput(
                    v.Sku,
                    v.TitleAr,
                    v.TitleEn,
                    v.Attributes)),
            ];

        Result<ProductSummaryDto> result = await dispatcher
            .SendAsync(
                new CreateProductDraftCommand(
                    storeId,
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
            ? Results.Created($"/api/v1/catalog/products/{result.Value.ProductId:D}", result.Value)
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
    }
}
