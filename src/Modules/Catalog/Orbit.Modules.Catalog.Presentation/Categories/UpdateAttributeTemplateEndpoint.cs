using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Categories.CreateCategory;
using Orbit.Modules.Catalog.Application.Categories.UpdateAttributeTemplate;

namespace Orbit.Modules.Catalog.Presentation.Categories;

internal static class UpdateAttributeTemplateEndpoint
{
    public static RouteHandlerBuilder MapUpdateAttributeTemplate(this RouteGroupBuilder group) =>
        group.MapPut("/categories/{categoryId:guid}/attribute-template", HandleAsync)
            .RequireAuthorization(CatalogPolicies.AdminOnly)
            .WithName("UpdateAttributeTemplate")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<IResult> HandleAsync(
        Guid categoryId,
        UpdateAttributeTemplateRequest request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!CatalogClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            return CatalogClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        IReadOnlyList<AttributeDefinitionInput> definitions =
        [
            .. (request.Definitions ?? []).Select(static a => new AttributeDefinitionInput(
                a.Key,
                a.LabelAr,
                a.LabelEn,
                a.DataType,
                a.IsRequired,
                a.AllowedValues)),
        ];

        Result result = await dispatcher
            .SendAsync(new UpdateAttributeTemplateCommand(categoryId, actorUserId, definitions), cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.NoContent()
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
    }
}
