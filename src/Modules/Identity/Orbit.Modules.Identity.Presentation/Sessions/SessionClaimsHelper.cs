using System.Security.Claims;
using System.Text.Json;

using Microsoft.AspNetCore.Http;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Presentation.Sessions;

internal static class SessionClaimsHelper
{
    public static string? GetSubjectId(ClaimsPrincipal user) =>
        user.FindFirst("sub")?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

    public static IResult MissingSubjectProblem(HttpContext httpContext) =>
        Results.Problem(ProblemDetailsMapper.ToProblemDetails(
            Error.Unauthorized("Identity.Unauthenticated", "Authenticated subject claim is missing."),
            traceId: httpContext.TraceIdentifier,
            instance: httpContext.Request.Path));

    public static async Task<string?> TryReadReasonAsync(
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (httpContext.Request.ContentLength is null or 0 ||
            string.IsNullOrWhiteSpace(httpContext.Request.ContentType) ||
            !httpContext.Request.ContentType.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            RevokeSessionRequest? payload = await httpContext.Request
                .ReadFromJsonAsync<RevokeSessionRequest>(cancellationToken)
                .ConfigureAwait(false);
            return payload?.Reason;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
