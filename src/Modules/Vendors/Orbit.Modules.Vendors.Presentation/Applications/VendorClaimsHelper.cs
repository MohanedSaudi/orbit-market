using System.Security.Claims;

using Microsoft.AspNetCore.Http;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Vendors.Presentation.Applications;

internal static class VendorClaimsHelper
{
    public static bool TryGetUserId(ClaimsPrincipal user, out Guid userId)
    {
        string? raw = user.FindFirst("user_id")?.Value
            ?? user.FindFirst("sub")?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return Guid.TryParse(raw, out userId) && userId != Guid.Empty;
    }

    public static bool IsAdmin(ClaimsPrincipal user) =>
        user.IsInRole("Admin");

    public static IResult UnauthenticatedProblem(HttpContext httpContext) =>
        Results.Problem(ProblemDetailsMapper.ToProblemDetails(
            Error.Unauthorized("Vendors.Unauthenticated", "Authenticated user identifier claim is missing or invalid."),
            traceId: httpContext.TraceIdentifier,
            instance: httpContext.Request.Path));
}
