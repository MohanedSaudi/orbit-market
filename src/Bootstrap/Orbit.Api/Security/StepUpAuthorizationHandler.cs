using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Security.Claims;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Mvc;

using Orbit.BuildingBlocks.Application.Security;

namespace Orbit.Api.Security;

internal static class StepUpTelemetry
{
    public const string ActivitySourceName = "Orbit.Api.Security";
    public const string MeterName = "Orbit.Api.Security";
    public const string StepUpCounterName = "orbit.auth.step_up";

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);
    public static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> StepUpEvaluations =
        Meter.CreateCounter<long>(
            StepUpCounterName,
            "{evaluation}",
            "Step-up MFA authorization evaluations by outcome and reason.");
}

internal static partial class StepUpLog
{
    [LoggerMessage(
        EventId = 5101,
        Level = LogLevel.Information,
        Message = "Step-up MFA challenge emitted (reason={Reason}, requiredAcr={RequiredAcr}, maxAgeSeconds={MaxAgeSeconds}).")]
    public static partial void StepUpChallengeEmitted(
        ILogger logger,
        string reason,
        int requiredAcr,
        int maxAgeSeconds);
}

internal sealed class StepUpAuthorizationHandler(
    TimeProvider timeProvider,
    ILogger<StepUpAuthorizationHandler> logger) : AuthorizationHandler<StepUpMfaRequirement>
{
    private const string AcrClaimType = "acr";
    private const string LegacyAcrClaimType = "http://schemas.microsoft.com/claims/authnclassreference";
    private const string AuthTimeClaimType = "auth_time";
    private static readonly TimeSpan MaxFutureClockSkew = TimeSpan.FromMinutes(1);

    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        StepUpMfaRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        if (context.User.Identity?.IsAuthenticated != true)
        {
            return Task.CompletedTask;
        }

        using Activity? activity = StepUpTelemetry.ActivitySource.StartActivity("auth.step_up.evaluate");
        activity?.SetTag("orbit.auth.required_acr", requirement.MinimumAcr);
        activity?.SetTag("orbit.auth.max_age_seconds", requirement.MaxAgeSeconds);

        if (!TryGetAcrLevel(context.User, out int acrLevel) || acrLevel < requirement.MinimumAcr)
        {
            FailStepUp(
                context,
                requirement,
                reasonTag: "acr_insufficient",
                detail: $"Authentication level {requirement.MinimumAcr} is required for this operation.");
            return Task.CompletedTask;
        }

        if (!TryGetAuthTime(context.User, out DateTimeOffset authTime))
        {
            FailStepUp(
                context,
                requirement,
                reasonTag: "auth_time_missing",
                detail: "Recent MFA authentication timestamp (auth_time) is required for this operation.");
            return Task.CompletedTask;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (authTime > now.Add(MaxFutureClockSkew))
        {
            FailStepUp(
                context,
                requirement,
                reasonTag: "auth_time_invalid",
                detail: "Authentication timestamp is invalid; please re-authenticate with MFA.");
            return Task.CompletedTask;
        }

        TimeSpan age = now - authTime;
        if (age > TimeSpan.FromSeconds(requirement.MaxAgeSeconds))
        {
            FailStepUp(
                context,
                requirement,
                reasonTag: "auth_time_stale",
                detail: $"Authentication is older than the allowed {requirement.MaxAgeSeconds} seconds; please re-authenticate with MFA.");
            return Task.CompletedTask;
        }

        StepUpTelemetry.StepUpEvaluations.Add(
            1,
            new KeyValuePair<string, object?>("outcome", "allowed"),
            new KeyValuePair<string, object?>("reason", "satisfied"));
        context.Succeed(requirement);
        return Task.CompletedTask;
    }

    private void FailStepUp(
        AuthorizationHandlerContext context,
        StepUpMfaRequirement requirement,
        string reasonTag,
        string detail)
    {
        StepUpTelemetry.StepUpEvaluations.Add(
            1,
            new KeyValuePair<string, object?>("outcome", "challenged"),
            new KeyValuePair<string, object?>("reason", reasonTag));
        StepUpLog.StepUpChallengeEmitted(logger, reasonTag, requirement.MinimumAcr, requirement.MaxAgeSeconds);

        // Leave the requirement unsatisfied instead of calling context.Fail() so ASP.NET Core populates
        // AuthorizationFailure.FailedRequirements with all unmet requirements (preserving 403 when a
        // role/permission requirement also failed).
        if (context.Resource is HttpContext httpContext)
        {
            httpContext.Items[typeof(StepUpMfaFailureReason)] = new StepUpMfaFailureReason(
                this,
                requirement.MinimumAcr,
                requirement.MaxAgeSeconds,
                detail);
        }
    }

    private static bool TryGetAcrLevel(ClaimsPrincipal user, out int acrLevel)
    {
        string? rawAcr = user.FindFirst(AcrClaimType)?.Value
            ?? user.FindFirst(LegacyAcrClaimType)?.Value;

        if (string.IsNullOrWhiteSpace(rawAcr))
        {
            acrLevel = 0;
            return false;
        }

        return int.TryParse(rawAcr.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out acrLevel);
    }

    private static bool TryGetAuthTime(ClaimsPrincipal user, out DateTimeOffset authTime)
    {
        string? rawAuthTime = user.FindFirst(AuthTimeClaimType)?.Value;
        if (string.IsNullOrWhiteSpace(rawAuthTime) ||
            !long.TryParse(rawAuthTime.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long epochSeconds))
        {
            authTime = default;
            return false;
        }

        try
        {
            authTime = DateTimeOffset.FromUnixTimeSeconds(epochSeconds);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            authTime = default;
            return false;
        }
    }
}

internal sealed class StepUpAuthorizationMiddlewareResultHandler : IAuthorizationMiddlewareResultHandler
{
    private const string InsufficientAuthError = "insufficient_user_authentication";
    private const string ProblemType = "https://orbit.market/problems/insufficient-user-authentication";
    private readonly AuthorizationMiddlewareResultHandler _defaultHandler = new();

    public async Task HandleAsync(
        RequestDelegate next,
        HttpContext context,
        AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(authorizeResult);

        if (TryGetStepUpFailure(context, authorizeResult, out int requiredAcr, out int maxAgeSeconds, out string detail))
        {
            string acrValues = requiredAcr.ToString(CultureInfo.InvariantCulture);
            string maxAge = maxAgeSeconds.ToString(CultureInfo.InvariantCulture);

            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.Headers.WWWAuthenticate =
                $"Bearer error=\"{InsufficientAuthError}\", acr_values=\"{acrValues}\", max_age=\"{maxAge}\"";

            ProblemDetails problem = new()
            {
                Type = ProblemType,
                Title = "Step-up authentication required",
                Status = StatusCodes.Status401Unauthorized,
                Detail = detail,
                Instance = context.Request.Path,
            };

            problem.Extensions["traceId"] = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;
            problem.Extensions["error"] = InsufficientAuthError;
            problem.Extensions["acr_values"] = acrValues;
            problem.Extensions["max_age"] = maxAge;

            context.Response.ContentType = "application/problem+json";
            await context.Response.WriteAsJsonAsync(problem, context.RequestAborted).ConfigureAwait(false);
            return;
        }

        await _defaultHandler.HandleAsync(next, context, policy, authorizeResult).ConfigureAwait(false);
    }

    private static bool TryGetStepUpFailure(
        HttpContext context,
        PolicyAuthorizationResult authorizeResult,
        out int requiredAcr,
        out int maxAgeSeconds,
        out string detail)
    {
        requiredAcr = 0;
        maxAgeSeconds = 0;
        detail = string.Empty;

        if (!authorizeResult.Forbidden || authorizeResult.AuthorizationFailure is not { } failure)
        {
            return false;
        }

        List<StepUpMfaRequirement> failedStepUp = [];
        foreach (IAuthorizationRequirement requirement in failure.FailedRequirements)
        {
            if (requirement is StepUpMfaRequirement stepUpRequirement)
            {
                failedStepUp.Add(stepUpRequirement);
            }
            else
            {
                // Preserve 403 Forbidden if any non-step-up requirement (e.g., role/ownership policy) also failed.
                return false;
            }
        }

        if (failedStepUp.Count == 0)
        {
            return false;
        }

        requiredAcr = failedStepUp.Max(static req => req.MinimumAcr);
        maxAgeSeconds = failedStepUp.Min(static req => req.MaxAgeSeconds);

        detail = context.Items.TryGetValue(typeof(StepUpMfaFailureReason), out object? rawReason) &&
                 rawReason is StepUpMfaFailureReason reason
            ? reason.Message
            : $"Authentication level {requiredAcr} obtained within the last {maxAgeSeconds} seconds is required.";

        return true;
    }
}
