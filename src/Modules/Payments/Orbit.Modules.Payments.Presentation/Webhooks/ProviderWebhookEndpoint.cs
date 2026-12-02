using System.Text;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.PaymentIntents.ProcessProviderWebhook;

namespace Orbit.Modules.Payments.Presentation.Webhooks;

internal sealed record ProviderWebhookResponse(
    string Status,
    string ProviderEventId,
    Guid PaymentIntentId);

internal static class ProviderWebhookEndpoint
{
    private const int MaxBodyBytes = 256 * 1024;

    public static RouteHandlerBuilder MapProviderWebhookEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        // Signed external provider webhook: authenticated via HMAC-SHA512 + 5-minute replay window
        // in IProviderWebhookVerifier rather than user JWT/cookie auth.
        return group
            .MapPost("/webhooks/provider", HandleAsync)
            .WithName("ProcessProviderWebhook")
            .AllowAnonymous()
            .Produces<ProviderWebhookResponse>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> HandleAsync(
        HttpContext httpContext,
        IProviderWebhookVerifier verifier,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        string? instance = httpContext.Request.Path.HasValue ? httpContext.Request.Path.Value : null;

        Result<string> bodyResult = await ReadRawBodyAsync(httpContext.Request, cancellationToken).ConfigureAwait(false);
        if (bodyResult.IsFailure)
        {
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(bodyResult.Error, instance: instance));
        }

        string? signatureHeader = httpContext.Request.Headers.TryGetValue(verifier.SignatureHeaderName, out var sigValues)
            ? sigValues.ToString()
            : null;
        string? timestampHeader = httpContext.Request.Headers.TryGetValue(verifier.TimestampHeaderName, out var tsValues)
            ? tsValues.ToString()
            : null;

        Result<VerifiedProviderWebhook> verification = verifier.Verify(
            bodyResult.Value,
            signatureHeader,
            timestampHeader);

        if (verification.IsFailure)
        {
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(verification.Error, instance: instance));
        }

        Result<ProcessProviderWebhookResult> processed = await dispatcher.SendAsync(
            new ProcessProviderWebhookCommand(verification.Value, bodyResult.Value),
            cancellationToken).ConfigureAwait(false);

        if (processed.IsFailure)
        {
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(processed.Error, instance: instance));
        }

        string status = processed.Value.WasDuplicate ? "duplicate" : "processed";
        return Results.Ok(new ProviderWebhookResponse(
            status,
            processed.Value.ProviderEventId,
            processed.Value.PaymentIntentId));
    }

    private static async Task<Result<string>> ReadRawBodyAsync(
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        if (request.ContentLength is > MaxBodyBytes)
        {
            return Error.Validation("Payments.WebhookPayloadTooLarge", "Provider webhook payload exceeds maximum allowed size.");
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
                return Error.Validation("Payments.WebhookPayloadTooLarge", "Provider webhook payload exceeds maximum allowed size.");
            }

            buffer.Write(chunk, 0, read);
        }

        return Result.Success(Encoding.UTF8.GetString(buffer.ToArray()));
    }
}
