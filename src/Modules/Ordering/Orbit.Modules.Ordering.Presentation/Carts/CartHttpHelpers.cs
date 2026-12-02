using System.Security.Claims;
using System.Security.Cryptography;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Carts;

namespace Orbit.Modules.Ordering.Presentation.Carts;

internal static class OrderingClaimsHelper
{
    public static bool TryGetUserId(ClaimsPrincipal user, out Guid userId)
    {
        string? raw = user.FindFirst("user_id")?.Value
            ?? user.FindFirst("sub")?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return Guid.TryParse(raw, out userId) && userId != Guid.Empty;
    }

    public static IResult UnauthenticatedProblem(HttpContext httpContext) =>
        Results.Problem(ProblemDetailsMapper.ToProblemDetails(
            Error.Unauthorized("Ordering.Unauthenticated", "Authenticated user identifier claim is missing or invalid."),
            traceId: httpContext.TraceIdentifier,
            instance: httpContext.Request.Path));
}

internal static class GuestCartCookieHelper
{
    public const string CookieName = "orbit_guest_cart";

    private static readonly TimeSpan GuestCookieTtl = TimeSpan.FromDays(7);

    public static bool TryReadGuestToken(HttpRequest request, out string guestToken)
    {
        if (request.Cookies.TryGetValue(CookieName, out string? raw) &&
            !string.IsNullOrWhiteSpace(raw))
        {
            string trimmed = raw.Trim();
            if (trimmed.Length <= CartOwnerRules.MaxGuestTokenLength && IsSafeToken(trimmed))
            {
                guestToken = trimmed;
                return true;
            }
        }

        guestToken = string.Empty;
        return false;
    }

    public static string GenerateGuestToken()
    {
        Span<byte> bytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(bytes);
        return WebEncoders.Base64UrlEncode(bytes);
    }

    public static void WriteGuestCookie(HttpContext httpContext, string guestToken, DateTimeOffset? expiresAt)
    {
        CookieOptions options = CreateBaseOptions(httpContext);
        if (expiresAt.HasValue)
        {
            options.Expires = expiresAt.Value;
        }
        else
        {
            options.MaxAge = GuestCookieTtl;
        }

        httpContext.Response.Cookies.Append(CookieName, guestToken, options);
    }

    public static void DeleteGuestCookie(HttpContext httpContext)
    {
        CookieOptions options = CreateBaseOptions(httpContext);
        httpContext.Response.Cookies.Delete(CookieName, options);
    }

    private static CookieOptions CreateBaseOptions(HttpContext httpContext) =>
        new()
        {
            HttpOnly = true,
            Secure = httpContext.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            IsEssential = true,
        };

    private static bool IsSafeToken(string token)
    {
        foreach (char c in token)
        {
            bool allowed = char.IsAsciiLetterOrDigit(c) || c is '-' or '_';
            if (!allowed)
            {
                return false;
            }
        }

        return true;
    }
}
