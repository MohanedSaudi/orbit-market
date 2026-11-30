using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Sessions.HandleBackChannelLogout;

namespace Orbit.Modules.Identity.Presentation.Webhooks;

internal static class BackChannelLogoutEndpoint
{
    public static RouteHandlerBuilder MapBackChannelLogout(this RouteGroupBuilder group) =>
        group.MapPost("/backchannel-logout", HandleAsync)
            .AllowAnonymous()
            .WithName("KeycloakBackChannelLogout")
            .Produces(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

    private static async Task<IResult> HandleAsync(
        HttpContext httpContext,
        IBackChannelLogoutTokenValidator tokenValidator,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        if (!httpContext.Request.HasFormContentType)
        {
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                Error.Validation("Identity.Session.InvalidContentType", "Expected application/x-www-form-urlencoded body."),
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
        }

        IFormCollection form = await httpContext.Request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
        string? logoutToken = form["logout_token"];
        if (string.IsNullOrWhiteSpace(logoutToken))
        {
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                Error.Validation("Identity.Session.LogoutTokenRequired", "Missing logout_token form parameter."),
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
        }

        Result<BackChannelLogoutClaims> validationResult = await tokenValidator
            .ValidateAsync(logoutToken, cancellationToken)
            .ConfigureAwait(false);

        if (validationResult.IsFailure)
        {
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                validationResult.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
        }

        BackChannelLogoutClaims claims = validationResult.Value;
        Result processResult = await dispatcher
            .SendAsync(
                new HandleBackChannelLogoutCommand(claims.KeycloakSubjectId, claims.KeycloakSessionId, claims.TokenId),
                cancellationToken)
            .ConfigureAwait(false);

        if (processResult.IsFailure)
        {
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                processResult.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
        }

        httpContext.Response.Headers.CacheControl = "no-store";
        return Results.Ok();
    }
}
