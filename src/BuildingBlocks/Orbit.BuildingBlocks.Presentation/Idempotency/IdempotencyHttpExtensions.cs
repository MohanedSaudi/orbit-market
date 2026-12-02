using System.Globalization;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Idempotency;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Presentation.Idempotency;

/// <summary>Standard HTTP header names used by Orbit idempotent endpoints.</summary>
public static class IdempotencyHttpHeaders
{
    public const string HeaderName = "Idempotency-Key";

    public const string ReplayedHeaderName = "Idempotency-Replayed";

    public const string RetryAfterHeaderName = "Retry-After";

    internal const string HttpContextItemKey = "Orbit.IdempotencyKey";
}

/// <summary>HTTP header extraction and RFC 9457 ProblemDetails response mapping for <c>Idempotency-Key</c> endpoints.</summary>
public static class IdempotencyHttpExtensions
{
    /// <summary>Extracts and validates a single non-empty <c>Idempotency-Key</c> header from <paramref name="request"/>.</summary>
    public static Result<string> GetIdempotencyKey(this HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!request.Headers.TryGetValue(IdempotencyHttpHeaders.HeaderName, out StringValues values) || values.Count == 0)
        {
            return Result.Failure<string>(IdempotencyErrors.MissingKey);
        }

        if (values.Count > 1)
        {
            return Result.Failure<string>(IdempotencyErrors.InvalidKey);
        }

        string? raw = values[0];
        if (string.IsNullOrWhiteSpace(raw))
        {
            return Result.Failure<string>(IdempotencyErrors.MissingKey);
        }

        string trimmed = raw.Trim();
        if (trimmed.Length > IdempotencyOptions.MaxKeyLength || HasControlCharacters(trimmed))
        {
            return Result.Failure<string>(IdempotencyErrors.InvalidKey);
        }

        return Result.Success(trimmed);
    }

    /// <summary>Returns the validated <c>Idempotency-Key</c> stored by <see cref="RequireIdempotencyKey(RouteHandlerBuilder)"/>.</summary>
    public static string GetRequiredIdempotencyKey(this HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        if (httpContext.Items.TryGetValue(IdempotencyHttpHeaders.HttpContextItemKey, out object? cached)
            && cached is string cachedKey
            && !string.IsNullOrWhiteSpace(cachedKey))
        {
            return cachedKey;
        }

        Result<string> parsed = httpContext.Request.GetIdempotencyKey();
        return parsed.IsSuccess
            ? parsed.Value
            : throw new InvalidOperationException($"Missing or invalid {IdempotencyHttpHeaders.HeaderName} header ({parsed.Error.Code}).");
    }

    /// <summary>
    /// Maps a failed <see cref="Result"/> to an RFC 9457 ProblemDetails <see cref="IResult"/>, translating
    /// <c>Idempotency.PayloadMismatch</c> to <c>422 Unprocessable Entity</c> and <c>Idempotency.InProgress</c>
    /// to <c>409 Conflict</c> with a <c>Retry-After</c> header.
    /// </summary>
    public static IResult ToIdempotentProblemResult(
        this Result result,
        HttpContext httpContext,
        int? retryAfterSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(httpContext);

        if (result.IsSuccess)
        {
            throw new ArgumentException("A successful result cannot be mapped to ProblemDetails.", nameof(result));
        }

        return result.Error.ToIdempotentProblemResult(httpContext, retryAfterSeconds);
    }

    /// <summary>
    /// Maps an <see cref="Error"/> to an RFC 9457 ProblemDetails <see cref="IResult"/>, translating
    /// <c>Idempotency.PayloadMismatch</c> to <c>422 Unprocessable Entity</c> and <c>Idempotency.InProgress</c>
    /// to <c>409 Conflict</c> with a <c>Retry-After</c> header.
    /// </summary>
    public static IResult ToIdempotentProblemResult(
        this Error error,
        HttpContext httpContext,
        int? retryAfterSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(httpContext);

        string instance = httpContext.Request.Path.HasValue ? httpContext.Request.Path.Value! : string.Empty;
        string? normalizedInstance = instance.Length > 0 ? instance : null;

        if (string.Equals(error.Code, IdempotencyErrors.PayloadMismatchCode, StringComparison.Ordinal))
        {
            ProblemDetails problem = ProblemDetailsMapper.ToProblemDetails(
                error,
                instance: normalizedInstance,
                validationStatusCode: StatusCodes.Status422UnprocessableEntity);
            return Results.Problem(problem);
        }

        if (string.Equals(error.Code, IdempotencyErrors.InProgressCode, StringComparison.Ordinal))
        {
            IIdempotencyExecutionContext? executionContext = httpContext.RequestServices?.GetService<IIdempotencyExecutionContext>();
            int resolvedRetryAfter = Math.Max(
                1,
                retryAfterSeconds
                ?? executionContext?.RetryAfterSeconds
                ?? IdempotencyOptions.DefaultRetryAfterSeconds);

            ProblemDetails problem = ProblemDetailsMapper.ToProblemDetails(error, instance: normalizedInstance);
            return new ProblemWithRetryAfterHttpResult(Results.Problem(problem), resolvedRetryAfter);
        }

        ProblemDetails defaultProblem = ProblemDetailsMapper.ToProblemDetails(error, instance: normalizedInstance);
        return Results.Problem(defaultProblem);
    }

    /// <summary>Applies <c>Idempotency-Key</c>, <c>Idempotency-Replayed</c>, and <c>Retry-After</c> headers from execution context.</summary>
    public static void ApplyIdempotencyResponseHeaders(this HttpResponse response, IIdempotencyExecutionContext? context)
    {
        ArgumentNullException.ThrowIfNull(response);

        if (context is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(context.IdempotencyKey))
        {
            response.Headers[IdempotencyHttpHeaders.HeaderName] = context.IdempotencyKey;
        }

        if (context.WasReplayed)
        {
            response.Headers[IdempotencyHttpHeaders.ReplayedHeaderName] = "true";
        }

        if (context.RetryAfterSeconds is > 0 && !response.Headers.ContainsKey(IdempotencyHttpHeaders.RetryAfterHeaderName))
        {
            response.Headers[IdempotencyHttpHeaders.RetryAfterHeaderName] = context.RetryAfterSeconds.Value.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Adds an endpoint filter requiring a valid <c>Idempotency-Key</c> header and propagating replay/retry headers.</summary>
    public static RouteHandlerBuilder RequireIdempotencyKey(this RouteHandlerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddEndpointFilter<IdempotencyEndpointFilter>();
    }

    /// <summary>Adds an endpoint filter requiring a valid <c>Idempotency-Key</c> header on every endpoint in the route group.</summary>
    public static RouteGroupBuilder RequireIdempotencyKey(this RouteGroupBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddEndpointFilter<IdempotencyEndpointFilter>();
    }

    private static bool HasControlCharacters(string value)
    {
        foreach (char c in value)
        {
            if (char.IsControl(c))
            {
                return true;
            }
        }

        return false;
    }

    private sealed class ProblemWithRetryAfterHttpResult(IResult inner, int retryAfterSeconds) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);
            httpContext.Response.Headers[IdempotencyHttpHeaders.RetryAfterHeaderName] =
                retryAfterSeconds.ToString(CultureInfo.InvariantCulture);
            return inner.ExecuteAsync(httpContext);
        }
    }

    private sealed class IdempotencyHeadersHttpResult(IResult inner, IIdempotencyExecutionContext? executionContext) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);
            httpContext.Response.ApplyIdempotencyResponseHeaders(executionContext);
            return inner.ExecuteAsync(httpContext);
        }
    }

    internal sealed class IdempotencyEndpointFilter : IEndpointFilter
    {
        public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(next);

            Result<string> keyResult = context.HttpContext.Request.GetIdempotencyKey();
            if (keyResult.IsFailure)
            {
                return keyResult.ToIdempotentProblemResult(context.HttpContext);
            }

            context.HttpContext.Items[IdempotencyHttpHeaders.HttpContextItemKey] = keyResult.Value;

            object? endpointResult = await next(context).ConfigureAwait(false);
            IIdempotencyExecutionContext? executionContext = context.HttpContext.RequestServices?.GetService<IIdempotencyExecutionContext>();

            if (endpointResult is IResult httpResult)
            {
                return new IdempotencyHeadersHttpResult(httpResult, executionContext);
            }

            context.HttpContext.Response.ApplyIdempotencyResponseHeaders(executionContext);
            return endpointResult;
        }
    }
}
