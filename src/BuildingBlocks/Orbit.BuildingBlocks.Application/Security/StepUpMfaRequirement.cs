using Microsoft.AspNetCore.Authorization;

namespace Orbit.BuildingBlocks.Application.Security;

/// <summary>
/// Authorization requirement enforcing step-up MFA authentication level (<c>acr</c>) and
/// recency (<c>auth_time</c> within <c>max_age</c> seconds) per RFC 9470.
/// </summary>
public sealed class StepUpMfaRequirement : IAuthorizationRequirement
{
    public StepUpMfaRequirement(
        int minimumAcr = StepUpMfaPolicies.DefaultMinimumAcr,
        int maxAgeSeconds = StepUpMfaPolicies.DefaultMaxAgeSeconds)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumAcr, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxAgeSeconds, 0);

        MinimumAcr = minimumAcr;
        MaxAgeSeconds = maxAgeSeconds;
    }

    public int MinimumAcr { get; }

    public int MaxAgeSeconds { get; }
}

/// <summary>
/// Authorization failure reason signaling that an authenticated caller did not satisfy
/// a <see cref="StepUpMfaRequirement"/> and must receive an HTTP <c>401</c> RFC 9470 step-up challenge.
/// </summary>
public sealed class StepUpMfaFailureReason(
    IAuthorizationHandler handler,
    int requiredAcr,
    int maxAgeSeconds,
    string message) : AuthorizationFailureReason(handler, message)
{
    public int RequiredAcr { get; } = requiredAcr;

    public int MaxAgeSeconds { get; } = maxAgeSeconds;
}
