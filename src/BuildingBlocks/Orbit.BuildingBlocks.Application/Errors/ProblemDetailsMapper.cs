using System.Diagnostics;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Application.Errors;

/// <summary>Maps failed <see cref="Result"/>s to RFC 9457 <see cref="ProblemDetails"/> with <c>traceId</c> and error <c>code</c>.</summary>
public static class ProblemDetailsMapper
{
    public const string TraceIdKey = "traceId";

    public const string CodeKey = "code";

    public const string ErrorsKey = "errors";

    public static int GetStatusCode(ErrorType errorType) => errorType switch
    {
        ErrorType.Validation => StatusCodes.Status400BadRequest,
        ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
        ErrorType.Forbidden => StatusCodes.Status403Forbidden,
        ErrorType.NotFound => StatusCodes.Status404NotFound,
        ErrorType.Conflict => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status500InternalServerError
    };

    /// <param name="error">The failure to map.</param>
    /// <param name="traceId">Trace id to expose; defaults to <see cref="Activity.Current"/>.</param>
    /// <param name="instance">Optional URI reference of the specific occurrence.</param>
    /// <param name="validationStatusCode">400 (default) or 422 for <see cref="ErrorType.Validation"/>.</param>
    public static ProblemDetails ToProblemDetails(
        Error error,
        string? traceId = null,
        string? instance = null,
        int validationStatusCode = StatusCodes.Status400BadRequest)
    {
        ArgumentNullException.ThrowIfNull(error);
        if (validationStatusCode is not (StatusCodes.Status400BadRequest or StatusCodes.Status422UnprocessableEntity))
        {
            throw new ArgumentOutOfRangeException(
                nameof(validationStatusCode), validationStatusCode, "Validation errors map to 400 or 422.");
        }

        var status = error.Type == ErrorType.Validation ? validationStatusCode : GetStatusCode(error.Type);
        var problem = new ProblemDetails
        {
            Type = TypeUri(status),
            Title = ReasonPhrases.GetReasonPhrase(status),
            Status = status,
            Detail = error.Description,
            Instance = instance
        };
        problem.Extensions[CodeKey] = error.Code;

        if (error.ValidationErrors.Count > 0)
        {
            problem.Extensions[ErrorsKey] = error.ValidationErrors.ToDictionary(
                static pair => pair.Key,
                static pair => pair.Value.ToArray(),
                StringComparer.Ordinal);
        }

        var resolvedTraceId = traceId ?? Activity.Current?.Id;
        if (resolvedTraceId is not null)
        {
            problem.Extensions[TraceIdKey] = resolvedTraceId;
        }

        return problem;
    }

    public static ProblemDetails ToProblemDetails(
        Result result,
        string? traceId = null,
        string? instance = null,
        int validationStatusCode = StatusCodes.Status400BadRequest)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.IsSuccess)
        {
            throw new ArgumentException("A successful result cannot be mapped to ProblemDetails.", nameof(result));
        }

        return ToProblemDetails(result.Error, traceId, instance, validationStatusCode);
    }

    private static string TypeUri(int status) => status switch
    {
        StatusCodes.Status400BadRequest => "https://tools.ietf.org/html/rfc9110#section-15.5.1",
        StatusCodes.Status401Unauthorized => "https://tools.ietf.org/html/rfc9110#section-15.5.2",
        StatusCodes.Status403Forbidden => "https://tools.ietf.org/html/rfc9110#section-15.5.4",
        StatusCodes.Status404NotFound => "https://tools.ietf.org/html/rfc9110#section-15.5.5",
        StatusCodes.Status409Conflict => "https://tools.ietf.org/html/rfc9110#section-15.5.10",
        StatusCodes.Status422UnprocessableEntity => "https://tools.ietf.org/html/rfc9110#section-15.5.21",
        _ => "https://tools.ietf.org/html/rfc9110#section-15.6.1"
    };
}
