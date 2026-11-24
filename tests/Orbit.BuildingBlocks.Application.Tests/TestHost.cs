using System.Diagnostics;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Caching;
using Orbit.BuildingBlocks.Application.Idempotency;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Tracing;
using Orbit.BuildingBlocks.Application.Transactions;

namespace Orbit.BuildingBlocks.Application.Tests;

internal sealed class InvocationLog
{
    private readonly List<string> _entries = [];
    private readonly List<CancellationToken> _tokens = [];
    private readonly Lock _gate = new();

    public void Add(string entry)
    {
        lock (_gate)
        {
            _entries.Add(entry);
        }
    }

    public void AddToken(CancellationToken token)
    {
        lock (_gate)
        {
            _tokens.Add(token);
        }
    }

    public IReadOnlyList<string> Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries];
            }
        }
    }

    public IReadOnlyList<CancellationToken> Tokens
    {
        get
        {
            lock (_gate)
            {
                return [.. _tokens];
            }
        }
    }
}

internal static class TestHost
{
    public static ServiceProvider Create(
        Action<IServiceCollection>? configureServices = null,
        Action<DispatcherOptions>? configureDispatcher = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<InvocationLog>();
        services.AddSingleton<RecordingLoggerProvider>();
        services.AddLogging(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Debug);
            builder.Services.AddSingleton<ILoggerProvider>(sp => sp.GetRequiredService<RecordingLoggerProvider>());
        });
        services.AddSingleton<FakeUnitOfWork>();
        services.AddSingleton<IUnitOfWork>(sp => sp.GetRequiredService<FakeUnitOfWork>());
        services.AddSingleton<IIdempotencyStore, FakeIdempotencyStore>();
        services.AddSingleton<IQueryCache, FakeQueryCache>();

        services.AddOrbitDispatcher(options =>
        {
            options.RegisterServicesFromAssemblyContaining<CreateWidget>();
            configureDispatcher?.Invoke(options);
        });

        configureServices?.Invoke(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    public static IDispatcher Dispatcher(this AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<IDispatcher>();

    public static InvocationLog Log(this IServiceProvider provider) =>
        provider.GetRequiredService<InvocationLog>();

    public static RecordingLoggerProvider Logs(this IServiceProvider provider) =>
        provider.GetRequiredService<RecordingLoggerProvider>();
}

internal sealed record LogEntry(
    string Category,
    LogLevel Level,
    EventId EventId,
    string Message,
    IReadOnlyDictionary<string, object?> State,
    Exception? Exception);

internal sealed class RecordingLoggerProvider(InvocationLog log) : ILoggerProvider
{
    private readonly List<LogEntry> _entries = [];
    private readonly Lock _gate = new();

    public IReadOnlyList<LogEntry> Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries];
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new RecordingLogger(this, categoryName);

    public void Dispose()
    {
    }

    private void Record(LogEntry entry)
    {
        if (entry.EventId.Name == "CommandHandling")
        {
            log.Add("Logging");
        }

        lock (_gate)
        {
            _entries.Add(entry);
        }
    }

    private sealed class RecordingLogger(RecordingLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var properties = state is IEnumerable<KeyValuePair<string, object?>> pairs
                ? pairs.ToDictionary(pair => pair.Key, pair => pair.Value)
                : [];
            owner.Record(new LogEntry(category, logLevel, eventId, formatter(state, exception), properties, exception));
        }
    }
}

/// <summary>Captures dispatcher activities that belong to the current test's trace only.</summary>
internal sealed class TraceCapture : IDisposable
{
    private readonly ActivityListener _listener;
    private readonly Activity _root;
    private readonly List<Activity> _stopped = [];
    private readonly Lock _gate = new();

    public TraceCapture(Action<Activity>? onStarted = null)
    {
        _root = new Activity("test-root").Start();
        var traceId = _root.TraceId;
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == DispatcherTelemetry.ActivitySourceName,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStarted = activity =>
            {
                if (activity.TraceId == traceId)
                {
                    onStarted?.Invoke(activity);
                }
            },
            ActivityStopped = activity =>
            {
                if (activity.TraceId == traceId)
                {
                    lock (_gate)
                    {
                        _stopped.Add(activity);
                    }
                }
            }
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public IReadOnlyList<Activity> Activities
    {
        get
        {
            lock (_gate)
            {
                return [.. _stopped];
            }
        }
    }

    public void Dispose()
    {
        _root.Stop();
        _listener.Dispose();
    }
}

/// <summary>Every timestamp read advances the clock by a fixed step, making elapsed times deterministic.</summary>
internal sealed class SteppingTimeProvider(TimeSpan step) : TimeProvider
{
    private long _ticks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Interlocked.Add(ref _ticks, step.Ticks);
}
