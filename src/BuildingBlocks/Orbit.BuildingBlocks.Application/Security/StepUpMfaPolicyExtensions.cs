using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace Orbit.BuildingBlocks.Application.Security;

/// <summary>Well-known authorization policy constants for RFC 9470 step-up MFA.</summary>
public static class StepUpMfaPolicies
{
    public const string Default = "StepUpMfa";
    public const int DefaultMinimumAcr = 2;
    public const int DefaultMaxAgeSeconds = 300;
}

/// <summary>Reusable helpers to apply <see cref="StepUpMfaRequirement"/> to policies and Minimal API endpoints.</summary>
public static class StepUpMfaPolicyExtensions
{
    public static AuthorizationPolicyBuilder RequireStepUpMfa(
        this AuthorizationPolicyBuilder builder,
        int acr = StepUpMfaPolicies.DefaultMinimumAcr,
        int maxAgeSeconds = StepUpMfaPolicies.DefaultMaxAgeSeconds)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder
            .RequireAuthenticatedUser()
            .AddRequirements(new StepUpMfaRequirement(acr, maxAgeSeconds));
    }

    public static AuthorizationOptions AddStepUpMfaPolicy(
        this AuthorizationOptions options,
        string policyName = StepUpMfaPolicies.Default,
        int acr = StepUpMfaPolicies.DefaultMinimumAcr,
        int maxAgeSeconds = StepUpMfaPolicies.DefaultMaxAgeSeconds)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(policyName);

        options.AddPolicy(policyName, policy => policy.RequireStepUpMfa(acr, maxAgeSeconds));
        return options;
    }

    public static RouteHandlerBuilder RequireStepUpMfa(
        this RouteHandlerBuilder builder,
        int acr = StepUpMfaPolicies.DefaultMinimumAcr,
        int maxAgeSeconds = StepUpMfaPolicies.DefaultMaxAgeSeconds)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.RequireAuthorization(policy => policy.RequireStepUpMfa(acr, maxAgeSeconds));
    }

    public static RouteGroupBuilder RequireStepUpMfa(
        this RouteGroupBuilder builder,
        int acr = StepUpMfaPolicies.DefaultMinimumAcr,
        int maxAgeSeconds = StepUpMfaPolicies.DefaultMaxAgeSeconds)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.RequireAuthorization(policy => policy.RequireStepUpMfa(acr, maxAgeSeconds));
    }
}
