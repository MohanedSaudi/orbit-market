using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;

using Orbit.Bff.Observability;
using Orbit.Bff.Sessions;

namespace Orbit.Bff.Impersonation;

internal sealed class BffImpersonationMiddleware(
    RedisTicketStore ticketStore,
    ImpersonationTokenService tokenService,
    IImpersonationAuditStream auditStream,
    TimeProvider clock,
    ILogger<BffImpersonationMiddleware> logger) : IMiddleware
{
    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        AuthenticateResult authResult = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (!authResult.Succeeded ||
            authResult.Ticket is null ||
            !ImpersonationTicketSerializer.TryRead(authResult.Ticket, out ImpersonationContext? imp) ||
            imp is null)
        {
            await next(context);
            return;
        }

        string path = context.Request.Path.Value ?? "/";
        string method = context.Request.Method;
        string traceId = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;

        context.Items[ImpersonationConstants.ContextHttpItemKey] = imp;

        // Allow stop/logout/nested-start endpoints to handle lifecycle transitions directly.
        if (IsLifecycleEndpoint(context.Request.Path))
        {
            await next(context);
            return;
        }

        DateTimeOffset now = clock.GetUtcNow();
        if (now >= imp.ExpiresAt)
        {
            await ExpireSessionAsync(authResult.Ticket, imp, method, path, traceId, context.RequestAborted);
            context.Items.Remove(ImpersonationConstants.ContextHttpItemKey);

            if (context.Request.Path.Equals("/bff/user", StringComparison.OrdinalIgnoreCase))
            {
                await next(context);
                return;
            }

            await WriteProblemAsync(
                context,
                StatusCodes.Status401Unauthorized,
                "https://orbit.market/problems/impersonation-expired",
                "Impersonation session expired",
                "Identity.Impersonation.Expired",
                "The time-boxed support impersonation session has expired.",
                guardrail: null,
                traceId,
                context.RequestAborted);
            return;
        }

        context.User = CreateDualIdentityPrincipal(imp, CookieAuthenticationDefaults.AuthenticationScheme);

        Activity? activity = Activity.Current;
        activity?.SetTag("orbit.impersonation.id", imp.ImpersonationId.ToString("D"));
        activity?.SetTag("orbit.impersonation.actor_id", imp.ActorSubjectId);
        activity?.SetTag("orbit.impersonation.subject_id", imp.SubjectKeycloakId);

        using IDisposable? logScope = logger.BeginScope(new Dictionary<string, object>(StringComparer.Ordinal)
        {
            [ImpersonationConstants.ImpersonationIdClaim] = imp.ImpersonationId.ToString("D"),
            [ImpersonationConstants.ActorIdClaim] = imp.ActorSubjectId,
            [ImpersonationConstants.SubjectIdClaim] = imp.SubjectKeycloakId,
        });

        if (ImpersonationMutationGuardrail.TryEvaluate(method, context.Request.Path, out string guardrailCategory))
        {
            ImpersonationAuditEntry blockedEntry = new(
                Guid.CreateVersion7(now),
                "impersonation.mutation_blocked",
                imp.ImpersonationId,
                imp.ActorSubjectId,
                imp.SubjectKeycloakId,
                method,
                path,
                StatusCodes.Status403Forbidden,
                "blocked",
                guardrailCategory,
                now,
                traceId);

            await TryAppendAuditBestEffortAsync(blockedEntry, context.RequestAborted);

            BffTelemetry.ImpersonationMutationsBlocked.Add(
                1,
                new KeyValuePair<string, object?>("guardrail", guardrailCategory));
            BffLog.ImpersonationMutationBlocked(
                logger,
                imp.ImpersonationId,
                imp.ActorSubjectId,
                imp.SubjectKeycloakId,
                method,
                path,
                guardrailCategory);
            activity?.SetTag("orbit.impersonation.outcome", "blocked");

            await WriteProblemAsync(
                context,
                StatusCodes.Status403Forbidden,
                "https://orbit.market/problems/impersonation-mutation-blocked",
                "Action forbidden during impersonation",
                "Identity.Impersonation.MutationBlocked",
                $"Mutations in category '{guardrailCategory}' are strictly forbidden during support impersonation.",
                guardrailCategory,
                traceId,
                context.RequestAborted);
            return;
        }

        ImpersonationAuditEntry requestEntry = new(
            Guid.CreateVersion7(now),
            "impersonation.request",
            imp.ImpersonationId,
            imp.ActorSubjectId,
            imp.SubjectKeycloakId,
            method,
            path,
            StatusCodes.Status200OK,
            "allowed",
            null,
            now,
            traceId);

        try
        {
            await auditStream.AppendAsync(requestEntry, context.RequestAborted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            BffTelemetry.ImpersonationAuditFailures.Add(1);
            BffLog.ImpersonationAuditWriteFailed(logger, imp.ImpersonationId, imp.ActorSubjectId, imp.SubjectKeycloakId, ex);

            await WriteProblemAsync(
                context,
                StatusCodes.Status503ServiceUnavailable,
                "https://orbit.market/problems/impersonation-audit-unavailable",
                "Impersonation audit unavailable",
                "Identity.Impersonation.AuditUnavailable",
                "Impersonated requests cannot proceed while the immutable audit stream is unavailable.",
                guardrail: null,
                traceId,
                context.RequestAborted);
            return;
        }

        context.Items[ImpersonationConstants.TokenHttpItemKey] = tokenService.CreateToken(imp);

        try
        {
            await next(context);
        }
        finally
        {
            int statusCode = context.Response.StatusCode;
            BffTelemetry.ImpersonationRequests.Add(
                1,
                new KeyValuePair<string, object?>("method", method),
                new KeyValuePair<string, object?>("status_code", statusCode));
            BffLog.ImpersonationRequestProcessed(
                logger,
                imp.ImpersonationId,
                imp.ActorSubjectId,
                imp.SubjectKeycloakId,
                method,
                path,
                statusCode);
            activity?.SetTag("orbit.impersonation.outcome", "allowed");
        }
    }

    private async Task ExpireSessionAsync(
        AuthenticationTicket ticket,
        ImpersonationContext imp,
        string method,
        string path,
        string traceId,
        CancellationToken cancellationToken)
    {
        ImpersonationTicketSerializer.Clear(ticket);
        if (ticket.Properties.Items.TryGetValue(BffSessionConstants.SessionKeyItem, out string? sessionKey) &&
            !string.IsNullOrWhiteSpace(sessionKey))
        {
            await ticketStore.RenewAsync(sessionKey, ticket, cancellationToken);
        }

        DateTimeOffset now = clock.GetUtcNow();
        ImpersonationAuditEntry expiredEntry = new(
            Guid.CreateVersion7(now),
            "impersonation.expired",
            imp.ImpersonationId,
            imp.ActorSubjectId,
            imp.SubjectKeycloakId,
            method,
            path,
            StatusCodes.Status401Unauthorized,
            "expired",
            "Time-boxed impersonation token expired.",
            now,
            traceId);

        await TryAppendAuditBestEffortAsync(expiredEntry, cancellationToken);

        BffTelemetry.ImpersonationSessions.Add(1, new KeyValuePair<string, object?>("outcome", "expired"));
        BffLog.ImpersonationExpired(logger, imp.ImpersonationId, imp.ActorSubjectId, imp.SubjectKeycloakId);
    }

    private async Task TryAppendAuditBestEffortAsync(ImpersonationAuditEntry entry, CancellationToken cancellationToken)
    {
        try
        {
            await auditStream.AppendAsync(entry, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            BffTelemetry.ImpersonationAuditFailures.Add(1);
            BffLog.ImpersonationAuditWriteFailed(logger, entry.ImpersonationId, entry.ActorId, entry.SubjectId, ex);
        }
    }

    private static ClaimsPrincipal CreateDualIdentityPrincipal(ImpersonationContext imp, string authenticationType)
    {
        List<Claim> claims =
        [
            new("sub", imp.SubjectKeycloakId),
            new(ImpersonationConstants.SubjectIdClaim, imp.SubjectKeycloakId),
            new(ImpersonationConstants.SubjectUserIdClaim, imp.SubjectUserId.ToString("D")),
            new(ImpersonationConstants.ActorIdClaim, imp.ActorSubjectId),
            new(ImpersonationConstants.ActorClaim, JsonSerializer.Serialize(new { sub = imp.ActorSubjectId })),
            new(ImpersonationConstants.ImpersonationIdClaim, imp.ImpersonationId.ToString("D")),
            new(ImpersonationConstants.ImpersonationExpiresAtClaim, imp.ExpiresAt.ToString("O", CultureInfo.InvariantCulture)),
            new("roles", "Buyer"),
        ];

        if (!string.IsNullOrWhiteSpace(imp.SubjectEmail))
        {
            claims.Add(new Claim("email", imp.SubjectEmail));
        }

        if (!string.IsNullOrWhiteSpace(imp.SubjectDisplayName))
        {
            claims.Add(new Claim("name", imp.SubjectDisplayName));
        }

        ClaimsIdentity identity = new(claims, authenticationType, nameType: "name", roleType: "roles");
        return new ClaimsPrincipal(identity);
    }

    private static bool IsLifecycleEndpoint(PathString path) =>
        path.Equals("/bff/impersonation/start", StringComparison.OrdinalIgnoreCase) ||
        path.Equals("/bff/impersonation/stop", StringComparison.OrdinalIgnoreCase) ||
        path.Equals("/bff/logout", StringComparison.OrdinalIgnoreCase);

    private static Task WriteProblemAsync(
        HttpContext context,
        int statusCode,
        string type,
        string title,
        string code,
        string detail,
        string? guardrail,
        string traceId,
        CancellationToken cancellationToken)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/problem+json";

        ProblemDetails problem = new()
        {
            Type = type,
            Title = title,
            Status = statusCode,
            Detail = detail,
            Instance = context.Request.Path,
        };

        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = traceId;
        if (!string.IsNullOrWhiteSpace(guardrail))
        {
            problem.Extensions["guardrail"] = guardrail;
        }

        return context.Response.WriteAsJsonAsync(
            problem,
            options: null,
            contentType: "application/problem+json",
            cancellationToken: cancellationToken);
    }
}
