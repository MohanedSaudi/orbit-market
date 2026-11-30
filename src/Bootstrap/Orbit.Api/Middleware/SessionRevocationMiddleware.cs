using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Security.Claims;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Presentation.Security;

using StackExchange.Redis;

namespace Orbit.Api.Middleware;

internal sealed record RevocationCheckResult(bool IsSessionRevoked, DateTimeOffset? UserNotBeforeUtc);

internal interface IRevocationCheckStore
{
    Task<RevocationCheckResult> CheckAsync(
        string? keycloakSessionId,
        string? keycloakSubjectId,
        CancellationToken cancellationToken);
}

internal sealed class SessionRevocationMiddlewareOptions
{
    public const string SectionName = "Security:SessionRevocation";

    public TimeSpan LocalCacheTtl { get; set; } = TimeSpan.FromMilliseconds(1500);
}

internal static class SessionRevocationTelemetry
{
    public const string MeterName = "Orbit.Identity";
    public const string RevocationsCounterName = "orbit.auth.revocations";
    public const string RedisFailClosedCounterName = "orbit.auth.redis_fail_closed";
    public const string RedisFailOpenCounterName = "orbit.auth.redis_fail_open";

    public static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> Revocations = Meter.CreateCounter<long>(
        RevocationsCounterName,
        unit: "{revocation}",
        description: "Session and token revocations enforced or recorded.");

    public static readonly Counter<long> RedisFailClosed = Meter.CreateCounter<long>(
        RedisFailClosedCounterName,
        unit: "{request}",
        description: "Requests rejected with 503 because Redis revocation store was unavailable on a fail-closed route.");

    public static readonly Counter<long> RedisFailOpen = Meter.CreateCounter<long>(
        RedisFailOpenCounterName,
        unit: "{request}",
        description: "Non-sensitive requests allowed to fail open with alert when Redis revocation store was unavailable.");
}

internal sealed partial class SessionRevocationMiddleware(
    IRevocationCheckStore revocationCheckStore,
    IOptions<SessionRevocationMiddlewareOptions> options,
    TimeProvider timeProvider,
    ILogger<SessionRevocationMiddleware> logger) : IMiddleware
{
    private const int MaxCacheEntriesBeforePrune = 10_000;
    private readonly ConcurrentDictionary<string, CachedEntry> _cache = new(StringComparer.Ordinal);

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        string? sid = context.User.FindFirst("sid")?.Value;
        string? sub = context.User.FindFirst("sub")?.Value
            ?? context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (string.IsNullOrWhiteSpace(sid) && string.IsNullOrWhiteSpace(sub))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        string trimmedSid = string.IsNullOrWhiteSpace(sid) ? string.Empty : sid.Trim();
        string trimmedSub = string.IsNullOrWhiteSpace(sub) ? string.Empty : sub.Trim();
        string cacheKey = $"{trimmedSid}|{trimmedSub}";
        DateTimeOffset now = timeProvider.GetUtcNow();

        RevocationCheckResult checkResult;
        if (_cache.TryGetValue(cacheKey, out CachedEntry? cached) && cached.ExpiresAtUtc > now)
        {
            checkResult = cached.Result;
        }
        else
        {
            try
            {
                checkResult = await revocationCheckStore
                    .CheckAsync(
                        trimmedSid.Length > 0 ? trimmedSid : null,
                        trimmedSub.Length > 0 ? trimmedSub : null,
                        context.RequestAborted)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is RedisException or TimeoutException or InvalidOperationException)
            {
                bool failClosed = context.GetEndpoint()?.Metadata.GetMetadata<FailClosedOnRevocationStoreFailureAttribute>() is not null;
                if (failClosed)
                {
                    SessionRevocationTelemetry.RedisFailClosed.Add(
                        1,
                        new KeyValuePair<string, object?>("route", context.Request.Path.Value ?? "/"));
                    LogRedisFailClosed(logger, context.Request.Method, context.Request.Path.Value ?? "/", ex);
                    await WriteProblemAsync(
                        context,
                        StatusCodes.Status503ServiceUnavailable,
                        "Identity.Session.RevocationStoreUnavailable",
                        "Session revocation verification is temporarily unavailable.",
                        context.RequestAborted).ConfigureAwait(false);
                    return;
                }

                SessionRevocationTelemetry.RedisFailOpen.Add(
                    1,
                    new KeyValuePair<string, object?>("route", context.Request.Path.Value ?? "/"));
                LogRedisFailOpen(logger, context.Request.Method, context.Request.Path.Value ?? "/", ex);
                await next(context).ConfigureAwait(false);
                return;
            }

            if (_cache.Count >= MaxCacheEntriesBeforePrune)
            {
                PruneExpiredEntries(now);
            }

            _cache[cacheKey] = new CachedEntry(checkResult, now + options.Value.LocalCacheTtl);
        }

        if (IsTokenRevoked(context.User, checkResult, out string rejectionReason))
        {
            SessionRevocationTelemetry.Revocations.Add(
                1,
                new KeyValuePair<string, object?>("source", "api_middleware"),
                new KeyValuePair<string, object?>("outcome", "rejected"),
                new KeyValuePair<string, object?>("reason", rejectionReason));
            LogTokenRejected(logger, rejectionReason, trimmedSid.Length > 0, trimmedSub.Length > 0);

            await WriteProblemAsync(
                context,
                StatusCodes.Status401Unauthorized,
                "Identity.Session.Revoked",
                "Session has been revoked.",
                context.RequestAborted).ConfigureAwait(false);
            return;
        }

        await next(context).ConfigureAwait(false);
    }

    private static bool IsTokenRevoked(
        ClaimsPrincipal user,
        RevocationCheckResult checkResult,
        out string rejectionReason)
    {
        if (checkResult.IsSessionRevoked)
        {
            rejectionReason = "sid_revoked";
            return true;
        }

        if (checkResult.UserNotBeforeUtc is { } notBeforeUtc)
        {
            DateTimeOffset? issuedAtUtc = TryReadIssuedAt(user);
            if (issuedAtUtc is null)
            {
                rejectionReason = "missing_iat_under_nbf";
                return true;
            }

            if (issuedAtUtc.Value < notBeforeUtc)
            {
                rejectionReason = "iat_before_not_before";
                return true;
            }
        }

        rejectionReason = string.Empty;
        return false;
    }

    private static DateTimeOffset? TryReadIssuedAt(ClaimsPrincipal user)
    {
        string? rawIat = user.FindFirst("iat")?.Value;
        if (string.IsNullOrWhiteSpace(rawIat) ||
            !long.TryParse(rawIat.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long unixSeconds))
        {
            return null;
        }

        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private void PruneExpiredEntries(DateTimeOffset now)
    {
        foreach (KeyValuePair<string, CachedEntry> entry in _cache)
        {
            if (entry.Value.ExpiresAtUtc <= now)
            {
                _cache.TryRemove(entry.Key, out _);
            }
        }
    }

    private static Task WriteProblemAsync(
        HttpContext context,
        int statusCode,
        string code,
        string detail,
        CancellationToken cancellationToken)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/problem+json";

        string title = statusCode == StatusCodes.Status503ServiceUnavailable
            ? "Service Unavailable"
            : "Unauthorized";

        ProblemDetails problem = new()
        {
            Type = statusCode == StatusCodes.Status503ServiceUnavailable
                ? "https://tools.ietf.org/html/rfc9110#section-15.6.4"
                : "https://tools.ietf.org/html/rfc9110#section-15.5.2",
            Title = title,
            Status = statusCode,
            Detail = detail,
            Instance = context.Request.Path,
        };

        problem.Extensions[ProblemDetailsMapper.CodeKey] = code;
        string? traceId = context.TraceIdentifier ?? Activity.Current?.Id;
        if (!string.IsNullOrWhiteSpace(traceId))
        {
            problem.Extensions[ProblemDetailsMapper.TraceIdKey] = traceId;
        }

        return context.Response.WriteAsJsonAsync(
            problem,
            options: null,
            contentType: "application/problem+json",
            cancellationToken: cancellationToken);
    }

    private sealed record CachedEntry(RevocationCheckResult Result, DateTimeOffset ExpiresAtUtc);

    [LoggerMessage(
        EventId = 4301,
        Level = LogLevel.Error,
        Message = "Redis revocation store unavailable for fail-closed endpoint {Method} {Route}; returning 503.")]
    private static partial void LogRedisFailClosed(ILogger logger, string method, string route, Exception exception);

    [LoggerMessage(
        EventId = 4302,
        Level = LogLevel.Warning,
        Message = "Redis revocation store unavailable for {Method} {Route}; failing open.")]
    private static partial void LogRedisFailOpen(ILogger logger, string method, string route, Exception exception);

    [LoggerMessage(
        EventId = 4303,
        Level = LogLevel.Warning,
        Message = "Rejected revoked session token (reason={Reason}, hasSid={HasSid}, hasSub={HasSub}).")]
    private static partial void LogTokenRejected(ILogger logger, string reason, bool hasSid, bool hasSub);
}

internal sealed class RedisRevocationCheckStore(IConnectionMultiplexer connectionMultiplexer) : IRevocationCheckStore
{
    private const string RevokedSidKeyPrefix = "orbit:revoked:sid";
    private const string RevokedNotBeforeKeyPrefix = "orbit:revoked:nbf";

    public async Task<RevocationCheckResult> CheckAsync(
        string? keycloakSessionId,
        string? keycloakSubjectId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IDatabase database = connectionMultiplexer.GetDatabase();
        Task<bool>? sidTask = !string.IsNullOrWhiteSpace(keycloakSessionId)
            ? database.KeyExistsAsync($"{RevokedSidKeyPrefix}:{keycloakSessionId.Trim()}")
            : null;
        Task<RedisValue>? nbfTask = !string.IsNullOrWhiteSpace(keycloakSubjectId)
            ? database.StringGetAsync($"{RevokedNotBeforeKeyPrefix}:{keycloakSubjectId.Trim()}")
            : null;

        if (sidTask is not null && nbfTask is not null)
        {
            await Task.WhenAll(sidTask, nbfTask).ConfigureAwait(false);
        }

        bool isSidRevoked = sidTask is not null && await sidTask.ConfigureAwait(false);
        DateTimeOffset? notBeforeUtc = null;

        if (nbfTask is not null)
        {
            RedisValue rawNbf = await nbfTask.ConfigureAwait(false);
            if (rawNbf.HasValue &&
                long.TryParse(rawNbf.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long unixSeconds))
            {
                notBeforeUtc = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
            }
        }

        return new RevocationCheckResult(isSidRevoked, notBeforeUtc);
    }
}

internal sealed class DevelopmentNoOpRevocationCheckStore : IRevocationCheckStore
{
    public Task<RevocationCheckResult> CheckAsync(
        string? keycloakSessionId,
        string? keycloakSubjectId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new RevocationCheckResult(IsSessionRevoked: false, UserNotBeforeUtc: null));
    }
}
