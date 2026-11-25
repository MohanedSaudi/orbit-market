using System.Diagnostics;

namespace Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;

/// <summary>Resolves W3C <c>traceparent</c> headers safely even when no <see cref="ActivityListener"/> is registered.</summary>
public static class TraceContextResolver
{
    public static bool TryResolveParentContext(string? envelopeTraceParent, out ActivityContext parentContext)
    {
        if (!string.IsNullOrWhiteSpace(envelopeTraceParent)
            && ActivityContext.TryParse(envelopeTraceParent.Trim(), traceState: null, isRemote: true, out parentContext))
        {
            return true;
        }

        if (Activity.Current is { } current && current.IdFormat == ActivityIdFormat.W3C)
        {
            parentContext = current.Context;
            return true;
        }

        parentContext = default;
        return false;
    }

    /// <summary>
    /// Returns the active producer span <c>traceparent</c> when started; otherwise preserves a valid incoming
    /// W3C <c>traceparent</c> (or current ambient W3C activity) so trace context is never lost without an OTel SDK.
    /// </summary>
    public static string? ResolveOutgoingTraceParent(Activity? startedActivity, string? envelopeTraceParent)
    {
        if (startedActivity is { IdFormat: ActivityIdFormat.W3C } && !string.IsNullOrWhiteSpace(startedActivity.Id))
        {
            return startedActivity.Id;
        }

        if (!string.IsNullOrWhiteSpace(envelopeTraceParent))
        {
            string trimmed = envelopeTraceParent.Trim();
            if (ActivityContext.TryParse(trimmed, traceState: null, isRemote: true, out _))
            {
                return trimmed;
            }
        }

        if (Activity.Current is { IdFormat: ActivityIdFormat.W3C } current && !string.IsNullOrWhiteSpace(current.Id))
        {
            return current.Id;
        }

        return null;
    }
}
