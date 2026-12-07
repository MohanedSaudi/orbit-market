using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

using Orbit.Bff.Observability;

namespace Orbit.Bff.Security;

internal sealed class BffCsrfMiddleware(
    IOptions<BffOptions> options,
    ILogger<BffCsrfMiddleware> logger) : IMiddleware
{
    private const string BackchannelLogoutPath = "/bff/backchannel-logout";

    private readonly BffSecurityOptions _security = options.Value.Security;

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        if (IsSafeMethod(context.Request.Method) ||
            context.Request.Path.Equals(BackchannelLogoutPath, StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        if (!HasValidCsrfHeader(context.Request))
        {
            await RejectAsync(context, "Missing or invalid anti-forgery header.", context.RequestAborted);
            return;
        }

        if (!HasAllowedOrigin(context.Request))
        {
            await RejectAsync(context, "Missing or untrusted Origin/Referer header.", context.RequestAborted);
            return;
        }

        await next(context);
    }

    private static bool IsSafeMethod(string method) =>
        HttpMethods.IsGet(method) ||
        HttpMethods.IsHead(method) ||
        HttpMethods.IsOptions(method) ||
        HttpMethods.IsTrace(method);

    private bool HasValidCsrfHeader(HttpRequest request)
    {
        return request.Headers.TryGetValue(_security.CsrfHeaderName, out Microsoft.Extensions.Primitives.StringValues values) &&
               values.Count == 1 &&
               string.Equals(values[0], _security.CsrfHeaderValue, StringComparison.Ordinal);
    }

    private bool HasAllowedOrigin(HttpRequest request)
    {
        string? candidateOrigin = ExtractRequestOrigin(request);
        if (string.IsNullOrWhiteSpace(candidateOrigin))
        {
            return false;
        }

        foreach (string allowed in _security.AllowedOrigins)
        {
            if (TryNormalizeOrigin(allowed, out string? normalizedAllowed) &&
                string.Equals(candidateOrigin, normalizedAllowed, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string? ExtractRequestOrigin(HttpRequest request)
    {
        if (request.Headers.TryGetValue("Origin", out Microsoft.Extensions.Primitives.StringValues originValues))
        {
            if (originValues.Count == 1 && !string.IsNullOrWhiteSpace(originValues[0]))
            {
                return TryNormalizeOrigin(originValues[0]!, out string? normalized) ? normalized : null;
            }

            return null;
        }

        if (request.Headers.TryGetValue("Referer", out Microsoft.Extensions.Primitives.StringValues refererValues) &&
            refererValues.Count == 1 &&
            !string.IsNullOrWhiteSpace(refererValues[0]))
        {
            return TryNormalizeOrigin(refererValues[0]!, out string? normalized) ? normalized : null;
        }

        return null;
    }

    private static bool TryNormalizeOrigin(string raw, out string? normalized)
    {
        if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme is not ("http" or "https")))
        {
            normalized = null;
            return false;
        }

        normalized = uri.GetLeftPart(UriPartial.Authority);
        return true;
    }

    private async Task RejectAsync(HttpContext context, string reason, CancellationToken cancellationToken)
    {
        BffTelemetry.CsrfBlocked.Add(1);
        BffLog.CsrfRejected(logger, context.Request.Method, context.Request.Path.ToString(), reason);

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        context.Response.ContentType = "application/problem+json";

        ProblemDetails problem = new()
        {
            Type = "https://orbit.market/problems/csrf-validation-failed",
            Title = "CSRF validation failed",
            Status = StatusCodes.Status403Forbidden,
            Detail = reason,
            Instance = context.Request.Path,
        };

        await context.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json", cancellationToken: cancellationToken);
    }
}
