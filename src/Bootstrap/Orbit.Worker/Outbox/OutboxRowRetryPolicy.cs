namespace Orbit.Worker.Outbox;

/// <summary>Outcome of evaluating an individual outbox row failure against retry/quarantine policy.</summary>
internal sealed record OutboxRowFailureDecision(
    int NextAttemptCount,
    bool ShouldQuarantine,
    DateTimeOffset? NextAttemptAt,
    DateTimeOffset? QuarantinedAt,
    TimeSpan? RetryDelay);

/// <summary>
/// Pure calculator for persistent per-row exponential retry deferral and poison-row quarantine.
/// </summary>
internal sealed class OutboxRowRetryPolicy
{
    private readonly OutboxPublisherOptions _options;
    private readonly Func<double> _randomUnitProvider;

    public OutboxRowRetryPolicy(
        OutboxPublisherOptions options,
        Func<double>? randomUnitProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        _options = options;
        _randomUnitProvider = randomUnitProvider ?? (() => Random.Shared.NextDouble());
    }

    public OutboxRowFailureDecision EvaluateFailure(int currentAttemptCount, DateTimeOffset utcNow)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(currentAttemptCount);

        DateTimeOffset normalizedNow = utcNow.ToUniversalTime();
        int nextAttemptCount = currentAttemptCount + 1;

        if (nextAttemptCount >= _options.MaxRowAttempts)
        {
            return new OutboxRowFailureDecision(
                NextAttemptCount: nextAttemptCount,
                ShouldQuarantine: true,
                NextAttemptAt: null,
                QuarantinedAt: normalizedNow,
                RetryDelay: null);
        }

        int exponent = Math.Min(nextAttemptCount - 1, 30);
        double multiplier = Math.Pow(2, exponent);

        double baseMs = Math.Min(
            _options.RowRetryInitialDelay.TotalMilliseconds * multiplier,
            _options.RowRetryMaxDelay.TotalMilliseconds);

        double jitteredMs = baseMs;
        double jitterFactor = _options.BackoffJitterFactor;
        if (jitterFactor > 0.0)
        {
            double sample = Math.Clamp(_randomUnitProvider(), 0.0, 1.0);
            double offset = ((sample * 2.0) - 1.0) * jitterFactor;
            jitteredMs = Math.Clamp(baseMs * (1.0 + offset), 1.0, _options.RowRetryMaxDelay.TotalMilliseconds);
        }

        TimeSpan delay = TimeSpan.FromMilliseconds(jitteredMs);
        return new OutboxRowFailureDecision(
            NextAttemptCount: nextAttemptCount,
            ShouldQuarantine: false,
            NextAttemptAt: normalizedNow + delay,
            QuarantinedAt: null,
            RetryDelay: delay);
    }
}
