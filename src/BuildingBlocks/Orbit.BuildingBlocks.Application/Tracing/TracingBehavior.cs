using System.Diagnostics;
using System.Diagnostics.Metrics;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Application.Tracing;

/// <summary>Names to register with OpenTelemetry (<c>AddSource</c> and <c>AddMeter</c>).</summary>
public static class DispatcherTelemetry
{
    public const string ActivitySourceName = "Orbit.Dispatcher";

    public const string MeterName = "Orbit.Dispatcher";

    public const string RequestDurationInstrument = "orbit.dispatcher.request.duration";
}

internal sealed class DispatcherInstrumentation : IDisposable
{
    public DispatcherInstrumentation(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);
        var meter = meterFactory.Create(DispatcherTelemetry.MeterName);
        RequestDuration = meter.CreateHistogram<double>(
            DispatcherTelemetry.RequestDurationInstrument,
            unit: "s",
            description: "Duration of requests handled by the dispatcher pipeline.");
    }

    public ActivitySource ActivitySource { get; } = new(DispatcherTelemetry.ActivitySourceName);

    public Histogram<double> RequestDuration { get; }

    public static bool RecordException(Activity? activity, Exception exception)
    {
        activity?.SetStatus(ActivityStatusCode.Error, exception.GetType().Name);
        activity?.AddException(exception);
        return false;
    }

    public Activity? StartActivity(string name, string kind)
    {
        var activity = ActivitySource.StartActivity(name, ActivityKind.Internal);
        activity?.SetTag("orbit.request.name", name);
        activity?.SetTag("orbit.request.kind", kind);
        return activity;
    }

    public void Dispose() => ActivitySource.Dispose();
}

internal sealed class TracingBehavior<TRequest, TResponse>(
    DispatcherInstrumentation instrumentation,
    TimeProvider timeProvider) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : Result
{
    private static readonly string RequestName = typeof(TRequest).Name;
    private static readonly string RequestKind = typeof(IBaseCommand).IsAssignableFrom(typeof(TRequest)) ? "command" : "query";

    public async Task<TResponse> HandleAsync(
        TRequest request,
        RequestHandlerContinuation<TResponse> continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        using var activity = instrumentation.StartActivity(RequestName, RequestKind);
        var started = timeProvider.GetTimestamp();
        try
        {
            var response = await continuation(cancellationToken).ConfigureAwait(false);
            Record(activity, response, timeProvider.GetElapsedTime(started));
            return response;
        }
        catch (Exception exception) when (DispatcherInstrumentation.RecordException(activity, exception))
        {
            throw;
        }
    }

    private void Record(Activity? activity, TResponse response, TimeSpan elapsed)
    {
        var tags = new TagList
        {
            { "orbit.request.name", RequestName },
            { "orbit.request.kind", RequestKind },
            { "orbit.request.outcome", response.IsSuccess ? "success" : "failure" }
        };

        if (response.IsFailure)
        {
            var errorType = response.Error.Type.ToString();
            tags.Add("orbit.error.code", response.Error.Code);
            tags.Add("orbit.error.type", errorType);
            activity?.SetStatus(ActivityStatusCode.Error, response.Error.Code);
            activity?.SetTag("orbit.error.code", response.Error.Code);
            activity?.SetTag("orbit.error.type", errorType);
        }
        else
        {
            activity?.SetStatus(ActivityStatusCode.Ok);
        }

        instrumentation.RequestDuration.Record(elapsed.TotalSeconds, tags);
    }
}
