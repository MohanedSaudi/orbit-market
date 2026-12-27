using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

using Orbit.Bff.Authentication;
using Orbit.Bff.Observability;
using Orbit.Bff.Security;
using Orbit.Bff.Sessions;

namespace Orbit.Bff.Impersonation;

internal static class BffImpersonationEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly HashSet<string> AllowedActorRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Support",
        "SupportAgent",
        "SeniorSupport",
        "Admin",
    };

    public static IEndpointRouteBuilder MapBffImpersonationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder group = endpoints.MapGroup("/bff/impersonation");
        group.MapPost("/start", HandleStartAsync).AllowAnonymous();
        group.MapPost("/stop", HandleStopAsync).AllowAnonymous();
        return endpoints;
    }

    private static async Task<IResult> HandleStartAsync(
        HttpContext context,
        BffStartImpersonationRequest? request,
        RedisTicketStore ticketStore,
        BffTokenRefreshService tokenRefreshService,
        IImpersonationAuditStream auditStream,
        IHttpClientFactory httpClientFactory,
        IOptions<BffOptions> bffOptions,
        IConfiguration configuration,
        TimeProvider clock,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        ILogger logger = loggerFactory.CreateLogger("Orbit.Bff.Impersonation");
        string traceId = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;

        AuthenticateResult authResult = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (!authResult.Succeeded || authResult.Ticket is null || authResult.Principal is null)
        {
            return Results.Unauthorized();
        }

        if (!IsAllowedImpersonator(authResult.Principal))
        {
            return Problem(
                StatusCodes.Status403Forbidden,
                "https://orbit.market/problems/forbidden",
                "Forbidden",
                "Identity.Impersonation.Forbidden",
                "Only authorized support agents may start buyer impersonation.",
                context.Request.Path,
                traceId);
        }

        if (ImpersonationTicketSerializer.TryRead(authResult.Ticket, out ImpersonationContext? existing) &&
            existing is not null &&
            clock.GetUtcNow() < existing.ExpiresAt)
        {
            return Problem(
                StatusCodes.Status409Conflict,
                "https://orbit.market/problems/impersonation-already-active",
                "Impersonation already active",
                "Identity.Impersonation.AlreadyActive",
                "Stop the active impersonation session before starting a new one.",
                context.Request.Path,
                traceId);
        }

        BffImpersonationOptions impOptions = bffOptions.Value.Impersonation;
        int maxDuration = Math.Clamp(impOptions.MaxDurationMinutes, 1, 30);

        if (request is null || request.TargetUserId == Guid.Empty)
        {
            return Problem(
                StatusCodes.Status422UnprocessableEntity,
                "https://tools.ietf.org/html/rfc9110#section-15.5.21",
                "Unprocessable Content",
                "Identity.Impersonation.TargetUserIdRequired",
                "Target buyer user id is required.",
                context.Request.Path,
                traceId);
        }

        string trimmedReason = request.Reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length == 0)
        {
            return Problem(
                StatusCodes.Status422UnprocessableEntity,
                "https://tools.ietf.org/html/rfc9110#section-15.5.21",
                "Unprocessable Content",
                "Identity.Impersonation.ReasonRequired",
                "A non-empty justification reason is required to start impersonation.",
                context.Request.Path,
                traceId);
        }

        if (trimmedReason.Length > 500)
        {
            return Problem(
                StatusCodes.Status422UnprocessableEntity,
                "https://tools.ietf.org/html/rfc9110#section-15.5.21",
                "Unprocessable Content",
                "Identity.Impersonation.ReasonTooLong",
                "Impersonation reason cannot exceed 500 characters.",
                context.Request.Path,
                traceId);
        }

        if (request.DurationMinutes is { } requestedDuration && (requestedDuration < 1 || requestedDuration > maxDuration))
        {
            return Problem(
                StatusCodes.Status422UnprocessableEntity,
                "https://tools.ietf.org/html/rfc9110#section-15.5.21",
                "Unprocessable Content",
                "Identity.Impersonation.InvalidDuration",
                $"Impersonation duration must be between 1 and {maxDuration} minutes.",
                context.Request.Path,
                traceId);
        }

        if (!authResult.Ticket.Properties.Items.TryGetValue(BffSessionConstants.SessionKeyItem, out string? sessionKey) ||
            string.IsNullOrWhiteSpace(sessionKey))
        {
            return Results.Unauthorized();
        }

        BffAccessTokenResult tokenResult = await tokenRefreshService.GetValidAccessTokenAsync(
            sessionKey,
            authResult.Ticket,
            cancellationToken);
        if (tokenResult.IsRevoked || string.IsNullOrWhiteSpace(tokenResult.AccessToken))
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Unauthorized();
        }

        string? apiBase = configuration["ReverseProxy:Clusters:orbit-api:Destinations:default:Address"];
        if (string.IsNullOrWhiteSpace(apiBase))
        {
            return Problem(
                StatusCodes.Status503ServiceUnavailable,
                "https://orbit.market/problems/service-unavailable",
                "Service Unavailable",
                "Identity.Impersonation.ApiUnavailable",
                "Downstream Orbit API address is not configured.",
                context.Request.Path,
                traceId);
        }

        Uri targetUri = new(new Uri(apiBase.TrimEnd('/') + "/"), impOptions.StartDownstreamPath.TrimStart('/'));
        using HttpClient apiClient = httpClientFactory.CreateClient("OrbitApiBackchannel");
        using HttpRequestMessage apiRequest = new(HttpMethod.Post, targetUri)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(
                    new
                    {
                        targetUserId = request.TargetUserId,
                        reason = trimmedReason,
                        durationMinutes = request.DurationMinutes ?? Math.Clamp(impOptions.DefaultDurationMinutes, 1, maxDuration),
                    },
                    JsonOptions),
                Encoding.UTF8,
                "application/json"),
        };
        apiRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenResult.AccessToken);

        using HttpResponseMessage apiResponse = await apiClient.SendAsync(apiRequest, cancellationToken);
        string apiBody = await apiResponse.Content.ReadAsStringAsync(cancellationToken);

        if (!apiResponse.IsSuccessStatusCode)
        {
            string contentType = apiResponse.Content.Headers.ContentType?.MediaType ?? "application/problem+json";
            return Results.Content(apiBody, contentType, statusCode: (int)apiResponse.StatusCode);
        }

        DownstreamStartResponse? started = JsonSerializer.Deserialize<DownstreamStartResponse>(apiBody, JsonOptions);
        if (started is null ||
            started.ImpersonationId == Guid.Empty ||
            string.IsNullOrWhiteSpace(started.ActorSubjectId) ||
            string.IsNullOrWhiteSpace(started.SubjectKeycloakId))
        {
            return Problem(
                StatusCodes.Status502BadGateway,
                "https://orbit.market/problems/bad-gateway",
                "Bad Gateway",
                "Identity.Impersonation.InvalidDownstreamResponse",
                "Received an invalid impersonation payload from the Identity service.",
                context.Request.Path,
                traceId);
        }

        DateTimeOffset now = clock.GetUtcNow();
        DateTimeOffset maxAllowedExpiry = now.AddMinutes(maxDuration);
        DateTimeOffset boundedExpiresAt = started.ExpiresAt <= maxAllowedExpiry ? started.ExpiresAt : maxAllowedExpiry;

        ImpersonationContext impContext = new(
            started.ImpersonationId,
            started.ActorUserId,
            started.ActorSubjectId,
            started.SubjectUserId,
            started.SubjectKeycloakId,
            started.SubjectEmail,
            started.SubjectDisplayName,
            trimmedReason,
            started.StartedAt,
            boundedExpiresAt);

        ImpersonationAuditEntry startAudit = new(
            Guid.CreateVersion7(now),
            "impersonation.started",
            impContext.ImpersonationId,
            impContext.ActorSubjectId,
            impContext.SubjectKeycloakId,
            HttpMethods.Post,
            context.Request.Path.Value ?? "/bff/impersonation/start",
            StatusCodes.Status200OK,
            "started",
            trimmedReason,
            now,
            traceId);

        try
        {
            await auditStream.AppendAsync(startAudit, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            BffTelemetry.ImpersonationAuditFailures.Add(1);
            BffLog.ImpersonationAuditWriteFailed(logger, impContext.ImpersonationId, impContext.ActorSubjectId, impContext.SubjectKeycloakId, ex);
            await NotifyDownstreamStopBestEffortAsync(
                sessionKey,
                authResult.Ticket,
                impContext,
                "AuditUnavailable",
                tokenRefreshService,
                httpClientFactory,
                impOptions,
                configuration,
                CancellationToken.None);
            return Problem(
                StatusCodes.Status503ServiceUnavailable,
                "https://orbit.market/problems/impersonation-audit-unavailable",
                "Impersonation audit unavailable",
                "Identity.Impersonation.AuditUnavailable",
                "Cannot activate impersonation while the immutable audit stream is unavailable.",
                context.Request.Path,
                traceId);
        }

        ImpersonationTicketSerializer.Write(authResult.Ticket, impContext);
        await ticketStore.RenewAsync(sessionKey, authResult.Ticket, cancellationToken);

        BffTelemetry.ImpersonationSessions.Add(1, new KeyValuePair<string, object?>("outcome", "started"));
        BffLog.ImpersonationStarted(
            logger,
            impContext.ImpersonationId,
            impContext.ActorSubjectId,
            impContext.SubjectKeycloakId,
            impContext.ExpiresAt);

        context.Response.Headers["Cache-Control"] = "no-store";
        return Results.Ok(new BffImpersonationStatusResponse(
            impContext.ImpersonationId,
            impContext.ActorSubjectId,
            impContext.SubjectUserId,
            impContext.SubjectKeycloakId,
            impContext.SubjectEmail,
            impContext.SubjectDisplayName,
            impContext.StartedAt,
            impContext.ExpiresAt));
    }

    private static async Task<IResult> HandleStopAsync(
        HttpContext context,
        BffStopImpersonationRequest? request,
        RedisTicketStore ticketStore,
        BffTokenRefreshService tokenRefreshService,
        IImpersonationAuditStream auditStream,
        IHttpClientFactory httpClientFactory,
        IOptions<BffOptions> bffOptions,
        IConfiguration configuration,
        TimeProvider clock,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        ILogger logger = loggerFactory.CreateLogger("Orbit.Bff.Impersonation");
        string traceId = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;

        AuthenticateResult authResult = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (!authResult.Succeeded || authResult.Ticket is null)
        {
            return Results.Unauthorized();
        }

        if (!ImpersonationTicketSerializer.TryRead(authResult.Ticket, out ImpersonationContext? imp) || imp is null)
        {
            return Results.NoContent();
        }

        ImpersonationTicketSerializer.Clear(authResult.Ticket);
        if (authResult.Ticket.Properties.Items.TryGetValue(BffSessionConstants.SessionKeyItem, out string? sessionKey) &&
            !string.IsNullOrWhiteSpace(sessionKey))
        {
            await ticketStore.RenewAsync(sessionKey, authResult.Ticket, cancellationToken);

            await NotifyDownstreamStopBestEffortAsync(
                sessionKey,
                authResult.Ticket,
                imp,
                request?.EndReason,
                tokenRefreshService,
                httpClientFactory,
                bffOptions.Value.Impersonation,
                configuration,
                cancellationToken);
        }

        DateTimeOffset now = clock.GetUtcNow();
        ImpersonationAuditEntry endedAudit = new(
            Guid.CreateVersion7(now),
            "impersonation.ended",
            imp.ImpersonationId,
            imp.ActorSubjectId,
            imp.SubjectKeycloakId,
            HttpMethods.Post,
            context.Request.Path.Value ?? "/bff/impersonation/stop",
            StatusCodes.Status204NoContent,
            "ended",
            string.IsNullOrWhiteSpace(request?.EndReason) ? "EndedByActor" : request.EndReason.Trim(),
            now,
            traceId);

        try
        {
            await auditStream.AppendAsync(endedAudit, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            BffTelemetry.ImpersonationAuditFailures.Add(1);
            BffLog.ImpersonationAuditWriteFailed(logger, imp.ImpersonationId, imp.ActorSubjectId, imp.SubjectKeycloakId, ex);
        }

        BffTelemetry.ImpersonationSessions.Add(1, new KeyValuePair<string, object?>("outcome", "ended"));
        BffLog.ImpersonationEnded(logger, imp.ImpersonationId, imp.ActorSubjectId, imp.SubjectKeycloakId);

        return Results.NoContent();
    }

    private static async Task NotifyDownstreamStopBestEffortAsync(
        string sessionKey,
        AuthenticationTicket ticket,
        ImpersonationContext imp,
        string? endReason,
        BffTokenRefreshService tokenRefreshService,
        IHttpClientFactory httpClientFactory,
        BffImpersonationOptions impOptions,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        string? apiBase = configuration["ReverseProxy:Clusters:orbit-api:Destinations:default:Address"];
        if (string.IsNullOrWhiteSpace(apiBase))
        {
            return;
        }

        try
        {
            BffAccessTokenResult tokenResult = await tokenRefreshService.GetValidAccessTokenAsync(
                sessionKey,
                ticket,
                cancellationToken);
            if (tokenResult.IsRevoked || string.IsNullOrWhiteSpace(tokenResult.AccessToken))
            {
                return;
            }

            Uri targetUri = new(new Uri(apiBase.TrimEnd('/') + "/"), impOptions.StopDownstreamPath.TrimStart('/'));
            using HttpClient apiClient = httpClientFactory.CreateClient("OrbitApiBackchannel");
            using HttpRequestMessage apiRequest = new(HttpMethod.Post, targetUri)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(
                        new
                        {
                            impersonationId = imp.ImpersonationId,
                            subjectUserId = imp.SubjectUserId,
                            endReason,
                        },
                        JsonOptions),
                    Encoding.UTF8,
                    "application/json"),
            };
            apiRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenResult.AccessToken);
            using HttpResponseMessage _ = await apiClient.SendAsync(apiRequest, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Never block exiting impersonation if downstream stop notification fails.
        }
    }

    private static bool IsAllowedImpersonator(ClaimsPrincipal principal) =>
        principal.FindAll("roles")
            .Concat(principal.FindAll(ClaimTypes.Role))
            .Any(claim => AllowedActorRoles.Contains(claim.Value));

    private static IResult Problem(
        int statusCode,
        string type,
        string title,
        string code,
        string detail,
        PathString instance,
        string traceId)
    {
        ProblemDetails problem = new()
        {
            Type = type,
            Title = title,
            Status = statusCode,
            Detail = detail,
            Instance = instance,
        };
        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = traceId;
        return Results.Problem(problem);
    }

    private sealed record BffStartImpersonationRequest(
        Guid TargetUserId,
        string? Reason,
        int? DurationMinutes = null);

    private sealed record BffStopImpersonationRequest(string? EndReason = null);

    private sealed record DownstreamStartResponse(
        Guid ImpersonationId,
        Guid ActorUserId,
        string ActorSubjectId,
        Guid SubjectUserId,
        string SubjectKeycloakId,
        string? SubjectEmail,
        string? SubjectDisplayName,
        string Reason,
        DateTimeOffset StartedAt,
        DateTimeOffset ExpiresAt);

    private sealed record BffImpersonationStatusResponse(
        Guid ImpersonationId,
        string ActorId,
        Guid SubjectUserId,
        string SubjectId,
        string? SubjectEmail,
        string? SubjectDisplayName,
        DateTimeOffset StartedAt,
        DateTimeOffset ExpiresAt);
}
