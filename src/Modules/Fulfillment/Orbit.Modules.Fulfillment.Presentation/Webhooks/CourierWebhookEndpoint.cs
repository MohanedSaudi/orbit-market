using System.Text;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Application.Abstractions;
using Orbit.Modules.Fulfillment.Application.Shipments.ProcessCourierWebhook;

namespace Orbit.Modules.Fulfillment.Presentation.Webhooks;

internal sealed record CourierWebhookResponse(
    string Status,
    string CarrierCode,
    string ExternalEventId,
    Guid? ShipmentId,
    string? ShipmentStatus);

internal static class CourierWebhookEndpoint
{
    private const int MaxBodyBytes = 256 * 1024;

    public static RouteHandlerBuilder MapCourierWebhookEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        // Signed external courier webhook: authenticated via HMAC-SHA256 + 5-minute replay window
        // in ICourierWebhookVerifier rather than user JWT/cookie auth.
        return group
            .MapPost("/webhooks/courier/{carrierCode}", HandleAsync)
            .WithName("ProcessCourierWebhook")
            .AllowAnonymous()
            .Produces<CourierWebhookResponse>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> HandleAsync(
        string carrierCode,
        HttpContext httpContext,
        ICourierWebhookVerifier verifier,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        string? instance = httpContext.Request.Path.HasValue ? httpContext.Request.Path.Value : null;

        Result<string> bodyResult = await ReadRawBodyAsync(httpContext.Request, cancellationToken).ConfigureAwait(false);
        if (bodyResult.IsFailure)
        {
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(bodyResult.Error, traceId: httpContext.TraceIdentifier, instance: instance));
        }

        string sigHeaderName = verifier.GetSignatureHeaderName(carrierCode);
        string tsHeaderName = verifier.GetTimestampHeaderName(carrierCode);

        string? signatureHeader = httpContext.Request.Headers.TryGetValue(sigHeaderName, out var sigValues)
            ? sigValues.ToString()
            : null;
        string? timestampHeader = httpContext.Request.Headers.TryGetValue(tsHeaderName, out var tsValues)
            ? tsValues.ToString()
            : null;

        Result<VerifiedCourierWebhook> verification = verifier.Verify(
            carrierCode,
            bodyResult.Value,
            signatureHeader,
            timestampHeader);
        if (verification.IsFailure)
        {
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(verification.Error, traceId: httpContext.TraceIdentifier, instance: instance));
        }

        Result<ProcessCourierWebhookResult> processed = await dispatcher
            .SendAsync(new ProcessCourierWebhookCommand(verification.Value, bodyResult.Value), cancellationToken)
            .ConfigureAwait(false);
        if (processed.IsFailure)
        {
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(processed.Error, traceId: httpContext.TraceIdentifier, instance: instance));
        }

        return Results.Ok(new CourierWebhookResponse(
            processed.Value.Outcome,
            processed.Value.CarrierCode,
            processed.Value.ExternalEventId,
            processed.Value.ShipmentId,
            processed.Value.ShipmentStatus));
    }

    private static async Task<Result<string>> ReadRawBodyAsync(
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        if (request.ContentLength is > MaxBodyBytes)
        {
            return Error.Validation("Fulfillment.WebhookPayloadTooLarge", "Courier webhook payload exceeds maximum allowed size.");
        }

        using MemoryStream buffer = new();
        byte[] chunk = new byte[4096];
        int totalRead = 0;

        while (true)
        {
            int read = await request.Body.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
            if (totalRead > MaxBodyBytes)
            {
                return Error.Validation("Fulfillment.WebhookPayloadTooLarge", "Courier webhook payload exceeds maximum allowed size.");
            }

            buffer.Write(chunk, 0, read);
        }

        return Result.Success(Encoding.UTF8.GetString(buffer.ToArray()));
    }
}
