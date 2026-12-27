using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Clicks;
using Orbit.Modules.Ads.Application.Clicks.RecordClick;

namespace Orbit.Modules.Ads.Presentation.Clicks;

internal sealed record RecordAdClickRequest(
    string ClickToken,
    string? SessionId = null);

internal sealed record RecordAdClickResponse(
    bool Accepted,
    bool Charged);

internal static class ClickEndpoints
{
    private const int MaxSessionIdLength = 128;
    private const int MaxUserAgentLength = 512;

    public static RouteGroupBuilder MapClickEndpoints(this RouteGroupBuilder adsGroup)
    {
        ArgumentNullException.ThrowIfNull(adsGroup);

        adsGroup.MapPost("/clicks", RecordClickAsync)
            .AllowAnonymous()
            .WithName("RecordAdClick")
            .Produces<RecordAdClickResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        return adsGroup;
    }

    private static async Task<IResult> RecordClickAsync(
        RecordAdClickRequest? request,
        ClaimsPrincipal user,
        IDispatcher dispatcher,
        IClickTelemetryHasher telemetryHasher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        string? userAgent = Truncate(httpContext.Request.Headers.UserAgent.FirstOrDefault(), MaxUserAgentLength);
        string sessionId = ResolveSessionId(request, user, httpContext, userAgent, telemetryHasher);
        string? ipHash = ComputeIpHash(httpContext, telemetryHasher);

        RecordClickCommand command = new(
            request?.ClickToken ?? string.Empty,
            sessionId,
            userAgent,
            ipHash);

        Result<RecordClickResult> result = await dispatcher
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            return AdsClaimsHelper.ToProblemResult(result.Error, httpContext);
        }

        bool accepted = string.Equals(result.Value.Validity, "Valid", StringComparison.OrdinalIgnoreCase);
        return Results.Ok(new RecordAdClickResponse(accepted, result.Value.Charged));
    }

    internal static string ResolveSessionId(
        RecordAdClickRequest? request,
        ClaimsPrincipal user,
        HttpContext httpContext,
        string? userAgent,
        IClickTelemetryHasher telemetryHasher)
    {
        _ = request;

        string candidate;
        if (user.Identity?.IsAuthenticated == true && AdsClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            candidate = $"u:{actorUserId:N}";
        }
        else if (httpContext.Request.Cookies.TryGetValue("orbit_session", out string? rawCookie)
            && telemetryHasher.TryVerifySignedSessionCookie(rawCookie, out string verifiedSessionId))
        {
            candidate = $"c:{verifiedSessionId}";
        }
        else
        {
            string remoteIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            string uaOrConn = !string.IsNullOrWhiteSpace(userAgent)
                ? userAgent
                : (!string.IsNullOrWhiteSpace(httpContext.Connection.Id) ? httpContext.Connection.Id : httpContext.TraceIdentifier);
            candidate = $"fp:{telemetryHasher.ComputeSessionFingerprint(remoteIp, uaOrConn)}";
        }

        string trimmed = candidate.Trim();
        return trimmed.Length <= MaxSessionIdLength ? trimmed : trimmed[..MaxSessionIdLength];
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    internal static string? ComputeIpHash(HttpContext httpContext, IClickTelemetryHasher telemetryHasher)
    {
        string? remoteIp = httpContext.Connection.RemoteIpAddress?.ToString();
        return string.IsNullOrWhiteSpace(remoteIp)
            ? null
            : telemetryHasher.ComputeIpHash(remoteIp);
    }
}
