using System.Diagnostics;

using Orbit.BuildingBlocks.Infrastructure.Persistence;

using Serilog.Core;
using Serilog.Events;

namespace Orbit.BuildingBlocks.Infrastructure.Observability;

/// <summary>Ambient <c>CorrelationId</c> storage synchronized with <see cref="Activity.Current"/> baggage.</summary>
public static class OrbitCorrelationContext
{
    public const string HeaderName = "X-Correlation-Id";
    public const string BaggageKey = "orbit.correlation_id";

    private static readonly AsyncLocal<string?> CurrentId = new();

    public static string? Current
    {
        get
        {
            string? local = CurrentId.Value;
            if (!string.IsNullOrWhiteSpace(local))
            {
                return local;
            }

            return Activity.Current?.GetBaggageItem(BaggageKey);
        }
    }

    public static IDisposable BeginScope(string correlationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);

        string normalized = correlationId.Trim();
        string? previous = CurrentId.Value;
        CurrentId.Value = normalized;

        Activity? activity = Activity.Current;
        string? previousBaggage = activity?.GetBaggageItem(BaggageKey);
        if (activity is not null)
        {
            activity.SetTag(BaggageKey, normalized);
            activity.SetBaggage(BaggageKey, normalized);
        }

        return new CorrelationScope(previous, activity, previousBaggage);
    }

    private sealed class CorrelationScope(string? previous, Activity? activity, string? previousBaggage) : IDisposable
    {
        public void Dispose()
        {
            CurrentId.Value = previous;
            if (activity is not null && previousBaggage is not null)
            {
                activity.SetBaggage(BaggageKey, previousBaggage);
            }
        }
    }
}

/// <summary>Enriches Serilog events with <c>CorrelationId</c>, <c>TraceId</c>, and <c>SpanId</c>.</summary>
public sealed class CorrelationIdEnricher : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        ArgumentNullException.ThrowIfNull(propertyFactory);

        Activity? activity = Activity.Current;
        string? correlationId = OrbitCorrelationContext.Current
            ?? (activity is { TraceId: var traceId } && traceId != default ? traceId.ToHexString() : null);

        if (!string.IsNullOrWhiteSpace(correlationId))
        {
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("CorrelationId", correlationId));
        }

        if (activity is not null && activity.TraceId != default)
        {
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("TraceId", activity.TraceId.ToHexString()));
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("SpanId", activity.SpanId.ToHexString()));
        }
    }
}

/// <summary>Propagates <c>X-Correlation-Id</c> on outgoing <see cref="HttpClient"/> calls.</summary>
internal sealed class CorrelationIdDelegatingHandler : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string? correlationId = OrbitCorrelationContext.Current;
        if (!string.IsNullOrWhiteSpace(correlationId) &&
            !request.Headers.Contains(OrbitCorrelationContext.HeaderName))
        {
            request.Headers.TryAddWithoutValidation(OrbitCorrelationContext.HeaderName, correlationId);
        }

        return base.SendAsync(request, cancellationToken);
    }
}

/// <summary>Populates outbox <c>correlation_id</c> and <c>trace_parent</c> from the active request context.</summary>
internal sealed class AmbientOutboxContext : IOutboxContext
{
    public string? CorrelationId =>
        OrbitCorrelationContext.Current
        ?? (Activity.Current is { TraceId: var traceId } && traceId != default ? traceId.ToHexString() : null);

    public string? CausationId => null;

    public string? TraceParent =>
        Activity.Current is { IdFormat: ActivityIdFormat.W3C } activity ? activity.Id : null;
}
