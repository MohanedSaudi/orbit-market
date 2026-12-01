using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Categories.CreateCategory;
using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Presentation.Categories;

internal static class CreateCategoryEndpoint
{
    public static RouteHandlerBuilder MapCreateCategory(this RouteGroupBuilder group) =>
        group.MapPost("/categories", HandleAsync)
            .RequireAuthorization(CatalogPolicies.AdminOnly)
            .WithName("CreateCategory")
            .Produces<CategoryDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<IResult> HandleAsync(
        CreateCategoryRequest request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!CatalogClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return CatalogClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        IReadOnlyList<AttributeDefinitionInput>? attributes = request.Attributes is null
            ? null
            : [
                .. request.Attributes.Select(static a => new AttributeDefinitionInput(
                    a.Key,
                    a.LabelAr,
                    a.LabelEn,
                    a.DataType,
                    a.IsRequired,
                    a.AllowedValues)),
            ];

        Result<CategoryDto> result = await dispatcher
            .SendAsync(
                new CreateCategoryCommand(
                    actorUserId,
                    request.NameAr,
                    request.NameEn,
                    request.Slug,
                    request.ParentId,
                    attributes),
                cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.Created($"/api/v1/catalog/categories/{result.Value.Id:D}", result.Value)
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
    }
}
