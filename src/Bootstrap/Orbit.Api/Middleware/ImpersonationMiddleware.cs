using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using Orbit.BuildingBlocks.Application.Errors;

namespace Orbit.Api.Middleware;

internal static class ImpersonationMiddlewareDefaults
{
    public const string TokenHeaderName = "X-Orbit-Impersonation-Token";
    public const string Issuer = "orbit-bff";
    public const string Audience = "orbit-api";
    public const string ActorIdClaim = "actor_id";
    public const string SubjectIdClaim = "subject_id";
    public const string SubjectUserIdClaim = "user_id";
    public const string ActorClaim = "act";
    public const string ImpersonationIdClaim = "impersonation_id";
}

internal sealed class ApiImpersonationOptions
{
    public const string SectionName = "Security:Impersonation";

    public string SigningSecret { get; set; } = string.Empty;

    public string Issuer { get; set; } = ImpersonationMiddlewareDefaults.Issuer;

    public string Audience { get; set; } = ImpersonationMiddlewareDefaults.Audience;
}

internal static class ApiImpersonationTelemetry
{
    public const string MeterName = "Orbit.Identity";
    public static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> ImpersonatedApiRequests = Meter.CreateCounter<long>(
        "orbit.api.impersonation.requests",
        unit: "{request}",
        description: "Impersonated requests validated by Orbit.Api.");

    public static readonly Counter<long> ImpersonationApiRejections = Meter.CreateCounter<long>(
        "orbit.api.impersonation.rejections",
        unit: "{request}",
        description: "Impersonated requests rejected by Orbit.Api due to invalid tokens or blocked mutations.");
}

internal sealed partial class ImpersonationMiddleware(
    IOptions<ApiImpersonationOptions> options,
    TimeProvider timeProvider,
    ILogger<ImpersonationMiddleware> logger) : IMiddleware
{
    private static readonly JsonWebTokenHandler TokenHandler = new() { MapInboundClaims = false };

    private static readonly HashSet<string> PasswordSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        "password",
        "passwords",
        "change-password",
        "reset-password",
        "update-password",
    };

    private static readonly HashSet<string> MfaSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        "mfa",
        "totp",
        "webauthn",
        "passkey",
        "passkeys",
        "2fa",
        "two-factor",
        "recovery-codes",
        "step-up",
    };

    private static readonly HashSet<string> BankSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        "bank-details",
        "bank-account",
        "bank-accounts",
        "payout-bank",
        "payout-account",
        "payout-accounts",
        "payout-batches",
    };

    private static readonly HashSet<string> SecurityAdminSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        "sessions",
        "roles",
        "suspend",
        "reinstate",
        "deletion-request",
    };

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        if (!context.Request.Headers.TryGetValue(ImpersonationMiddlewareDefaults.TokenHeaderName, out var rawHeader) ||
            string.IsNullOrWhiteSpace(rawHeader.FirstOrDefault()))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        string traceId = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;
        string path = context.Request.Path.Value ?? "/";
        string method = context.Request.Method;

        if (context.User.Identity?.IsAuthenticated != true)
        {
            ApiImpersonationTelemetry.ImpersonationApiRejections.Add(1, new KeyValuePair<string, object?>("reason", "unauthenticated"));
            await WriteProblemAsync(
                context,
                StatusCodes.Status401Unauthorized,
                "Identity.Impersonation.Unauthenticated",
                "Impersonation requires an authenticated support agent bearer token.",
                guardrail: null,
                traceId,
                context.RequestAborted).ConfigureAwait(false);
            return;
        }

        ApiImpersonationOptions cfg = options.Value;
        byte[] keyBytes = Encoding.UTF8.GetBytes(cfg.SigningSecret ?? string.Empty);
        if (keyBytes.Length < 32)
        {
            ApiImpersonationTelemetry.ImpersonationApiRejections.Add(1, new KeyValuePair<string, object?>("reason", "signing_not_configured"));
            await WriteProblemAsync(
                context,
                StatusCodes.Status401Unauthorized,
                "Identity.Impersonation.InvalidToken",
                "Impersonation token verification is not configured.",
                guardrail: null,
                traceId,
                context.RequestAborted).ConfigureAwait(false);
            return;
        }

        TokenValidationParameters validationParameters = new()
        {
            ValidIssuer = cfg.Issuer,
            ValidateIssuer = true,
            ValidAudience = cfg.Audience,
            ValidateAudience = true,
            IssuerSigningKey = new SymmetricSecurityKey(keyBytes),
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            LifetimeValidator = (notBefore, expires, _, _) =>
            {
                DateTimeOffset now = timeProvider.GetUtcNow();
                bool validNotBefore = notBefore is null || notBefore.Value <= now.AddSeconds(5).UtcDateTime;
                bool validExpires = expires is not null && expires.Value > now.UtcDateTime;
                return validNotBefore && validExpires;
            },
        };

        TokenValidationResult validationResult = await TokenHandler
            .ValidateTokenAsync(rawHeader.First()!.Trim(), validationParameters)
            .ConfigureAwait(false);

        if (!validationResult.IsValid || validationResult.SecurityToken is not JsonWebToken jwt)
        {
            ApiImpersonationTelemetry.ImpersonationApiRejections.Add(1, new KeyValuePair<string, object?>("reason", "invalid_or_expired_token"));
            LogTokenRejected(logger, validationResult.Exception?.GetType().Name ?? "invalid_token");
            await WriteProblemAsync(
                context,
                StatusCodes.Status401Unauthorized,
                "Identity.Impersonation.InvalidToken",
                "Impersonation token is invalid or expired.",
                guardrail: null,
                traceId,
                context.RequestAborted).ConfigureAwait(false);
            return;
        }

        string? bearerSubject = context.User.FindFirst("sub")?.Value
            ?? context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        string? actorId = jwt.TryGetClaim(ImpersonationMiddlewareDefaults.ActorIdClaim, out Claim? actorClaim)
            ? actorClaim.Value
            : null;
        string? subjectId = jwt.TryGetClaim(ImpersonationMiddlewareDefaults.SubjectIdClaim, out Claim? subjectClaim)
            ? subjectClaim.Value
            : jwt.Subject;
        string? subjectUserId = jwt.TryGetClaim(ImpersonationMiddlewareDefaults.SubjectUserIdClaim, out Claim? userIdClaim)
            ? userIdClaim.Value
            : null;
        string? impersonationId = jwt.Id;

        if (string.IsNullOrWhiteSpace(bearerSubject) ||
            string.IsNullOrWhiteSpace(actorId) ||
            string.IsNullOrWhiteSpace(subjectId) ||
            !string.Equals(bearerSubject.Trim(), actorId.Trim(), StringComparison.Ordinal))
        {
            ApiImpersonationTelemetry.ImpersonationApiRejections.Add(1, new KeyValuePair<string, object?>("reason", "actor_mismatch"));
            LogActorMismatch(logger, impersonationId ?? "<none>");
            await WriteProblemAsync(
                context,
                StatusCodes.Status401Unauthorized,
                "Identity.Impersonation.ActorMismatch",
                "Impersonation token actor does not match the authenticated bearer subject.",
                guardrail: null,
                traceId,
                context.RequestAborted).ConfigureAwait(false);
            return;
        }

        string normalizedActor = actorId.Trim();
        string normalizedSubject = subjectId.Trim();
        string normalizedImpId = string.IsNullOrWhiteSpace(impersonationId) ? "<none>" : impersonationId.Trim();

        Activity? activity = Activity.Current;
        activity?.SetTag("orbit.impersonation.id", normalizedImpId);
        activity?.SetTag("orbit.impersonation.actor_id", normalizedActor);
        activity?.SetTag("orbit.impersonation.subject_id", normalizedSubject);

        using IDisposable? scope = logger.BeginScope(new Dictionary<string, object>(StringComparer.Ordinal)
        {
            [ImpersonationMiddlewareDefaults.ImpersonationIdClaim] = normalizedImpId,
            [ImpersonationMiddlewareDefaults.ActorIdClaim] = normalizedActor,
            [ImpersonationMiddlewareDefaults.SubjectIdClaim] = normalizedSubject,
        });

        if (TryMatchBlockedMutation(method, context.Request.Path, out string guardrailCategory))
        {
            ApiImpersonationTelemetry.ImpersonationApiRejections.Add(
                1,
                new KeyValuePair<string, object?>("reason", $"blocked_{guardrailCategory}"));
            LogMutationBlocked(logger, normalizedImpId, normalizedActor, normalizedSubject, method, path, guardrailCategory);
            await WriteProblemAsync(
                context,
                StatusCodes.Status403Forbidden,
                "Identity.Impersonation.MutationBlocked",
                $"Mutations in category '{guardrailCategory}' are strictly forbidden during support impersonation.",
                guardrailCategory,
                traceId,
                context.RequestAborted).ConfigureAwait(false);
            return;
        }

        bool isStopEndpoint = HttpMethods.IsPost(method) &&
            context.Request.Path.Equals("/api/v1/identity/impersonation/stop", StringComparison.OrdinalIgnoreCase);

        if (!isStopEndpoint)
        {
            List<Claim> dualClaims =
            [
                new("sub", normalizedSubject),
                new(ImpersonationMiddlewareDefaults.SubjectIdClaim, normalizedSubject),
                new(ImpersonationMiddlewareDefaults.ActorIdClaim, normalizedActor),
                new(ImpersonationMiddlewareDefaults.ActorClaim, JsonSerializer.Serialize(new { sub = normalizedActor })),
                new(ImpersonationMiddlewareDefaults.ImpersonationIdClaim, normalizedImpId),
                new(ClaimTypes.Role, "Buyer"),
                new("roles", "Buyer"),
            ];

            if (!string.IsNullOrWhiteSpace(subjectUserId))
            {
                dualClaims.Add(new Claim(ImpersonationMiddlewareDefaults.SubjectUserIdClaim, subjectUserId.Trim()));
            }

            string authType = context.User.Identity.AuthenticationType ?? "Bearer";
            context.User = new ClaimsPrincipal(new ClaimsIdentity(dualClaims, authType, nameType: "name", roleType: ClaimTypes.Role));
        }

        try
        {
            await next(context).ConfigureAwait(false);
        }
        finally
        {
            int statusCode = context.Response.StatusCode;
            ApiImpersonationTelemetry.ImpersonatedApiRequests.Add(
                1,
                new KeyValuePair<string, object?>("method", method),
                new KeyValuePair<string, object?>("status_code", statusCode));
            LogImpersonatedRequest(logger, normalizedImpId, normalizedActor, normalizedSubject, method, path, statusCode);
        }
    }

    private static bool TryMatchBlockedMutation(string method, PathString path, out string category)
    {
        category = string.Empty;
        if (!(HttpMethods.IsPost(method) || HttpMethods.IsPut(method) || HttpMethods.IsPatch(method) || HttpMethods.IsDelete(method)))
        {
            return false;
        }

        string rawPath = path.Value ?? string.Empty;
        if (rawPath.Equals("/api/v1/identity/impersonation/stop", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string[] segments = rawPath.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string segment in segments)
        {
            if (PasswordSegments.Contains(segment) || segment.Contains("password", StringComparison.OrdinalIgnoreCase))
            {
                category = "password";
                return true;
            }

            if (MfaSegments.Contains(segment) || segment.StartsWith("mfa-", StringComparison.OrdinalIgnoreCase))
            {
                category = "mfa";
                return true;
            }

            if (BankSegments.Contains(segment) || segment.Contains("bank", StringComparison.OrdinalIgnoreCase))
            {
                category = "bank";
                return true;
            }

            if (SecurityAdminSegments.Contains(segment))
            {
                category = "security";
                return true;
            }
        }

        if (HttpMethods.IsDelete(method) && rawPath.EndsWith("/profiles/me", StringComparison.OrdinalIgnoreCase))
        {
            category = "security";
            return true;
        }

        return false;
    }

    private static Task WriteProblemAsync(
        HttpContext context,
        int statusCode,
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
            Type = statusCode == StatusCodes.Status403Forbidden
                ? "https://tools.ietf.org/html/rfc9110#section-15.5.4"
                : "https://tools.ietf.org/html/rfc9110#section-15.5.2",
            Title = statusCode == StatusCodes.Status403Forbidden ? "Forbidden" : "Unauthorized",
            Status = statusCode,
            Detail = detail,
            Instance = context.Request.Path,
        };

        problem.Extensions[ProblemDetailsMapper.CodeKey] = code;
        problem.Extensions[ProblemDetailsMapper.TraceIdKey] = traceId;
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

    [LoggerMessage(
        EventId = 5301,
        Level = LogLevel.Warning,
        Message = "Orbit.Api rejected impersonation token (reason={Reason}).")]
    private static partial void LogTokenRejected(ILogger logger, string reason);

    [LoggerMessage(
        EventId = 5302,
        Level = LogLevel.Warning,
        Message = "Orbit.Api rejected impersonation '{ImpersonationId}' because token actor_id did not match bearer subject.")]
    private static partial void LogActorMismatch(ILogger logger, string impersonationId);

    [LoggerMessage(
        EventId = 5303,
        Level = LogLevel.Warning,
        Message = "Orbit.Api blocked {Guardrail} mutation {Method} {Path} during impersonation '{ImpersonationId}' (actor_id={ActorId}, subject_id={SubjectId}).")]
    private static partial void LogMutationBlocked(
        ILogger logger,
        string impersonationId,
        string actorId,
        string subjectId,
        string method,
        string path,
        string guardrail);

    [LoggerMessage(
        EventId = 5304,
        Level = LogLevel.Information,
        Message = "Orbit.Api processed impersonated request {Method} {Path} -> {StatusCode} (impersonation_id={ImpersonationId}, actor_id={ActorId}, subject_id={SubjectId}).")]
    private static partial void LogImpersonatedRequest(
        ILogger logger,
        string impersonationId,
        string actorId,
        string subjectId,
        string method,
        string path,
        int statusCode);
}
