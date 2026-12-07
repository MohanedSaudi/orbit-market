using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

using Orbit.Bff.Observability;

namespace Orbit.Bff.Security;

internal sealed class BffRateLimitMiddleware(
    IBffRateLimitStore rateLimitStore,
    IOptions<BffOptions> options,
    ILogger<BffRateLimitMiddleware> logger) : IMiddleware
{
    private readonly BffOptions _options = options.Value;

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        BffRateLimitOptions rlOptions = _options.RateLimiting;
        if (!rlOptions.Enabled)
        {
            await next(context);
            return;
        }

        if (!TryMatchPolicy(context.Request, rlOptions, out string policyName, out BffRateLimitPolicyOptions? policy))
        {
            await next(context);
            return;
        }

        int permitLimit = Math.Max(1, policy.PermitLimit);
        TimeSpan window = TimeSpan.FromSeconds(Math.Max(1, policy.WindowSeconds));
        string partitionKey = BuildPartitionKey(context, policyName);

        BffRateLimitDecision decision;
        try
        {
            decision = await rateLimitStore.EvaluateAsync(
                policyName,
                partitionKey,
                permitLimit,
                window,
                context.RequestAborted);
        }
        catch (Exception) when (!rlOptions.FailClosedOnStoreError)
        {
            await next(context);
            return;
        }

        context.Response.Headers["X-RateLimit-Limit"] = decision.Limit.ToString(CultureInfo.InvariantCulture);
        context.Response.Headers["X-RateLimit-Remaining"] = decision.Remaining.ToString(CultureInfo.InvariantCulture);

        if (!decision.IsAllowed)
        {
            await RejectAsync(context, policyName, decision.RetryAfterSeconds, context.RequestAborted);
            return;
        }

        await next(context);
    }

    private static bool TryMatchPolicy(
        HttpRequest request,
        BffRateLimitOptions options,
        out string policyName,
        out BffRateLimitPolicyOptions policy)
    {
        string path = request.Path.Value ?? string.Empty;

        if ((HttpMethods.IsGet(request.Method) || HttpMethods.IsPost(request.Method)) &&
            path.Equals("/bff/login", StringComparison.OrdinalIgnoreCase))
        {
            policyName = "login";
            policy = options.Login;
            return true;
        }

        if (HttpMethods.IsPost(request.Method) && IsOtpPath(path))
        {
            policyName = "otp";
            policy = options.Otp;
            return true;
        }

        if (HttpMethods.IsPost(request.Method) && IsCheckoutPath(path))
        {
            policyName = "checkout";
            policy = options.Checkout;
            return true;
        }

        policyName = string.Empty;
        policy = options.Login;
        return false;
    }

    private static bool IsOtpPath(string path) =>
        path.StartsWith("/bff/otp", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("/bff/api/identity/otp", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("/bff/api/v1/identity/otp", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("/api/v1/identity/otp", StringComparison.OrdinalIgnoreCase);

    private static bool IsCheckoutPath(string path) =>
        path.Equals("/bff/api/ordering/checkout", StringComparison.OrdinalIgnoreCase) ||
        path.Equals("/bff/api/v1/ordering/checkout", StringComparison.OrdinalIgnoreCase) ||
        path.Equals("/api/v1/ordering/checkout", StringComparison.OrdinalIgnoreCase);

    private string BuildPartitionKey(HttpContext context, string policyName)
    {
        string ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        if (string.Equals(policyName, "checkout", StringComparison.Ordinal) &&
            context.Request.Cookies.TryGetValue(_options.Session.CookieName, out string? cookieValue) &&
            !string.IsNullOrWhiteSpace(cookieValue))
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(cookieValue));
            return $"{ip}:{Convert.ToHexStringLower(hash)[..16]}";
        }

        return ip;
    }

    private async Task RejectAsync(
        HttpContext context,
        string policyName,
        int retryAfterSeconds,
        CancellationToken cancellationToken)
    {
        Activity.Current?.SetTag("orbit.bff.rate_limit.policy", policyName);
        Activity.Current?.SetTag("orbit.bff.rate_limit.blocked", true);

        BffTelemetry.RateLimitBlocked.Add(1, new KeyValuePair<string, object?>("policy", policyName));
        BffLog.RateLimitRejected(
            logger,
            policyName,
            context.Request.Method,
            context.Request.Path.ToString(),
            retryAfterSeconds);

        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.Response.Headers["Retry-After"] = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);

        ProblemDetails problem = new()
        {
            Type = "https://orbit.market/problems/rate-limit-exceeded",
            Title = "Too many requests",
            Status = StatusCodes.Status429TooManyRequests,
            Detail = $"Rate limit exceeded for {policyName}. Retry after {retryAfterSeconds} seconds.",
            Instance = context.Request.Path,
        };
        problem.Extensions["traceId"] = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;

        await context.Response.WriteAsJsonAsync(
            problem,
            options: null,
            contentType: "application/problem+json",
            cancellationToken: cancellationToken);
    }
}
