using System.Text;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.UserProfiles.ProcessKeycloakWebhook;

namespace Orbit.Modules.Identity.Presentation.Webhooks;

internal static class KeycloakWebhookEndpoint
{
    public static RouteHandlerBuilder MapKeycloakWebhook(this RouteGroupBuilder group) =>
        group.MapPost("/webhooks/keycloak", HandleAsync)
            .AllowAnonymous()
            .WithName("KeycloakWebhook")
            .Produces(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

    private static async Task<IResult> HandleAsync(
        HttpContext httpContext,
        IKeycloakWebhookValidator webhookValidator,
        IKeycloakEventMapper eventMapper,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        string rawBody;
        using (StreamReader reader = new(httpContext.Request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true))
        {
            rawBody = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }

        string? signatureHeader = httpContext.Request.Headers[webhookValidator.SignatureHeaderName].FirstOrDefault();
        string? timestampHeader = httpContext.Request.Headers[webhookValidator.TimestampHeaderName].FirstOrDefault();

        WebhookValidationOutcome validation = webhookValidator.ValidateSignature(rawBody, signatureHeader, timestampHeader);
        if (!validation.IsValid)
        {
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                validation.Error!,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
        }

        Result<KeycloakWebhookEnvelope> parseResult = eventMapper.Parse(rawBody);
        if (parseResult.IsFailure)
        {
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                parseResult.Error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
        }

        Result<WebhookProcessOutcome> processResult = await dispatcher
            .SendAsync(new ProcessKeycloakWebhookCommand(parseResult.Value), cancellationToken)
            .ConfigureAwait(false);

        return processResult.Match(
            onSuccess: outcome => Results.Ok(new { status = outcome.ToString() }),
            onFailure: error => Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path)));
    }
}
