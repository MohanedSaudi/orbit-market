using System.Collections.Concurrent;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Checkout;

namespace Orbit.Modules.Ordering.Infrastructure.Gateways;

internal sealed class OrderingGatewayOptions
{
    public const string SectionName = "Ordering:Gateways";

    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(5);

    public int CircuitBreakerFailureThreshold { get; set; } = 5;

    public TimeSpan CircuitBreakerBreakDuration { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>
/// Lightweight, <see cref="TimeProvider"/>-backed per-gateway timeout and consecutive-failure circuit breaker
/// enforcing the single-hop resilient sync-call rule without introducing third-party packages.
/// </summary>
internal sealed class GatewayResiliencePolicy(
    OrderingGatewayOptions options,
    TimeProvider timeProvider)
{
    private readonly ConcurrentDictionary<string, CircuitState> _circuits = new(StringComparer.Ordinal);

    public async Task<Result<T>> ExecuteAsync<T>(
        string gatewayName,
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gatewayName);
        ArgumentNullException.ThrowIfNull(operation);

        CircuitState state = _circuits.GetOrAdd(gatewayName, static _ => new CircuitState());
        DateTimeOffset now = timeProvider.GetUtcNow();

        if (!state.TryEnter(now))
        {
            return Result.Failure<T>(CheckoutErrors.GatewayUnavailable(gatewayName));
        }

        using CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (options.Timeout > TimeSpan.Zero)
        {
            linkedCts.CancelAfter(options.Timeout);
        }

        try
        {
            T result = await operation(linkedCts.Token).ConfigureAwait(false);
            state.RecordSuccess();
            return Result.Success(result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            state.RecordFailure(
                timeProvider.GetUtcNow(),
                Math.Max(1, options.CircuitBreakerFailureThreshold),
                options.CircuitBreakerBreakDuration > TimeSpan.Zero
                    ? options.CircuitBreakerBreakDuration
                    : TimeSpan.FromSeconds(30));
            return Result.Failure<T>(CheckoutErrors.GatewayUnavailable(gatewayName));
        }
    }

    private sealed class CircuitState
    {
        private readonly Lock _gate = new();
        private int _consecutiveFailures;
        private DateTimeOffset? _openUntilUtc;

        public bool TryEnter(DateTimeOffset now)
        {
            lock (_gate)
            {
                if (_openUntilUtc is null)
                {
                    return true;
                }

                if (now >= _openUntilUtc.Value)
                {
                    return true;
                }

                return false;
            }
        }

        public void RecordSuccess()
        {
            lock (_gate)
            {
                _consecutiveFailures = 0;
                _openUntilUtc = null;
            }
        }

        public void RecordFailure(DateTimeOffset now, int threshold, TimeSpan breakDuration)
        {
            lock (_gate)
            {
                _consecutiveFailures++;
                if (_consecutiveFailures >= threshold)
                {
                    _openUntilUtc = now.Add(breakDuration);
                }
            }
        }
    }
}
