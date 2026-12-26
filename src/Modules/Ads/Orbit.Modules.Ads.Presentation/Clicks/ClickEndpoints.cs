using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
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
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        string sessionId = ResolveSessionId(request, user, httpContext);
        string? userAgent = Truncate(httpContext.Request.Headers.UserAgent.FirstOrDefault(), MaxUserAgentLength);
        string? ipHash = ComputeIpHash(httpContext);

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

    private static string ResolveSessionId(
        RecordAdClickRequest? request,
        ClaimsPrincipal user,
        HttpContext httpContext)
    {
        string? candidate = request?.SessionId;
        if (string.IsNullOrWhiteSpace(candidate))
        {
            candidate = httpContext.Request.Headers["X-Session-Id"].FirstOrDefault();
        }

        if (string.IsNullOrWhiteSpace(candidate))
        {
            candidate = httpContext.Request.Cookies["orbit_session"];
        }

        if (string.IsNullOrWhiteSpace(candidate) && AdsClaimsHelper.TryGetUserId(user, out Guid actorUserId))
        {
            candidate = actorUserId.ToString("N");
        }

        if (string.IsNullOrWhiteSpace(candidate))
        {
            candidate = httpContext.TraceIdentifier;
        }

        if (string.IsNullOrWhiteSpace(candidate))
        {
            candidate = httpContext.Connection.Id;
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

    private static string? ComputeIpHash(HttpContext httpContext)
    {
        string? remoteIp = httpContext.Connection.RemoteIpAddress?.ToString();
        if (string.IsNullOrWhiteSpace(remoteIp))
        {
            return null;
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(remoteIp));
        return Convert.ToHexStringLower(hash);
    }
}
