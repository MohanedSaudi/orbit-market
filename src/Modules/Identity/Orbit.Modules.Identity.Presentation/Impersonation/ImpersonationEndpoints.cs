using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Impersonation.StartImpersonation;
using Orbit.Modules.Identity.Application.Impersonation.StopImpersonation;
using Orbit.Modules.Identity.Presentation.Sessions;

namespace Orbit.Modules.Identity.Presentation.Impersonation;

internal sealed record StartImpersonationRequest(
    Guid TargetUserId,
    string? Reason,
    int? DurationMinutes = null);

internal sealed record StopImpersonationRequest(
    Guid ImpersonationId,
    Guid SubjectUserId,
    string? EndReason = null);

internal static class ImpersonationEndpoints
{
    public static RouteHandlerBuilder MapStartImpersonation(this RouteGroupBuilder group) =>
        group.MapPost("/impersonation/start", HandleStartAsync)
            .RequireAuthorization(IdentityPolicies.SupportImpersonator)
            .WithName("StartImpersonation")
            .Produces<StartImpersonationResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    public static RouteHandlerBuilder MapStopImpersonation(this RouteGroupBuilder group) =>
        group.MapPost("/impersonation/stop", HandleStopAsync)
            .RequireAuthorization(IdentityPolicies.SupportImpersonator)
            .WithName("StopImpersonation")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    private static async Task<IResult> HandleStartAsync(
        StartImpersonationRequest request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        string? actorSubjectId = SessionClaimsHelper.GetSubjectId(user);
        if (string.IsNullOrWhiteSpace(actorSubjectId))
        {
            return SessionClaimsHelper.MissingSubjectProblem(httpContext);
        }

        string? ipAddress = httpContext.Connection.RemoteIpAddress?.ToString();
        string? userAgent = httpContext.Request.Headers.UserAgent.FirstOrDefault();

        Result<StartImpersonationResponse> result = await dispatcher
            .SendAsync(
                new StartImpersonationCommand(
                    actorSubjectId,
                    request.TargetUserId,
                    request.Reason,
                    request.DurationMinutes,
                    ipAddress,
                    userAgent),
                cancellationToken)
            .ConfigureAwait(false);

        return result.Match(
            onSuccess: response => Results.Ok(response),
            onFailure: error => Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path,
                validationStatusCode: StatusCodes.Status422UnprocessableEntity)));
    }

    private static async Task<IResult> HandleStopAsync(
        StopImpersonationRequest request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        string? actorSubjectId = SessionClaimsHelper.GetSubjectId(user);
        if (string.IsNullOrWhiteSpace(actorSubjectId))
        {
            return SessionClaimsHelper.MissingSubjectProblem(httpContext);
        }

        string? ipAddress = httpContext.Connection.RemoteIpAddress?.ToString();
        string? userAgent = httpContext.Request.Headers.UserAgent.FirstOrDefault();

        Result result = await dispatcher
            .SendAsync(
                new StopImpersonationCommand(
                    actorSubjectId,
                    request.ImpersonationId,
                    request.SubjectUserId,
                    request.EndReason,
                    ipAddress,
                    userAgent),
                cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? Results.NoContent()
            : Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path,
                validationStatusCode: StatusCodes.Status422UnprocessableEntity));
    }
}
