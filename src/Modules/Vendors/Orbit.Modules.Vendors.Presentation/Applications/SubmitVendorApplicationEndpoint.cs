using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Applications.SubmitVendorApplication;

namespace Orbit.Modules.Vendors.Presentation.Applications;

internal static class SubmitVendorApplicationEndpoint
{
    public static RouteHandlerBuilder MapSubmitVendorApplication(this RouteGroupBuilder group) =>
        group.MapPost("/applications", HandleAsync)
            .RequireAuthorization()
            .WithName("SubmitVendorApplication")
            .Produces<SubmitVendorApplicationResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    private static async Task<IResult> HandleAsync(
        SubmitVendorApplicationRequest request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!VendorClaimsHelper.TryGetUserId(user, out Guid applicantUserId))
        {
            return VendorClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        IReadOnlyList<SubmitApplicationDocumentInput> documents = request.Documents is null
            ? []
            : [.. request.Documents.Select(static d => new SubmitApplicationDocumentInput(
                d.DocumentType,
                d.FileName,
                d.StorageKey,
                d.ContentType))];

        Result<Guid> result = await dispatcher
            .SendAsync(
                new SubmitVendorApplicationCommand(
                    applicantUserId,
                    request.BusinessName,
                    request.BusinessNameAr,
                    documents),
                cancellationToken)
            .ConfigureAwait(false);

        return result.Match(
            onSuccess: applicationId => Results.Created(
                $"/api/v1/vendors/applications/{applicationId:D}",
                new SubmitVendorApplicationResponse(applicationId)),
            onFailure: error => Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path,
                validationStatusCode: StatusCodes.Status422UnprocessableEntity)));
    }
}
