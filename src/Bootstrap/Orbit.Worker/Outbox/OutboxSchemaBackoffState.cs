namespace Orbit.Worker.Outbox;

/// <summary>
/// Process-local, per-schema bounded exponential backoff tracker with jitter.
/// Interim worker-level backoff: state does not survive restarts or coordinate across worker replicas.
/// Persistent per-message retry scheduling and poison-message isolation are tracked as a dedicated future task.
/// </summary>
internal sealed class OutboxSchemaBackoffState
{
    private readonly OutboxPublisherOptions _options;
    private readonly Func<double> _randomUnitProvider;
    private int _consecutiveFailures;
    private DateTimeOffset _nextEligibleAt = DateTimeOffset.MinValue;

    public OutboxSchemaBackoffState(
        OutboxPublisherOptions options,
        Func<double>? randomUnitProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        _options = options;
        _randomUnitProvider = randomUnitProvider ?? (() => Random.Shared.NextDouble());
    }

    public int ConsecutiveFailures => _consecutiveFailures;

    public DateTimeOffset NextEligibleAt => _nextEligibleAt;

    public bool IsInBackoff(DateTimeOffset utcNow) => utcNow < _nextEligibleAt;

    public TimeSpan RecordFailure(DateTimeOffset utcNow)
    {
        _consecutiveFailures++;
        int exponent = Math.Min(_consecutiveFailures - 1, 30);
        double multiplier = Math.Pow(2, exponent);

        double baseMs = Math.Min(
            _options.InitialBackoff.TotalMilliseconds * multiplier,
            _options.MaxBackoff.TotalMilliseconds);

        double jitterFactor = _options.BackoffJitterFactor;
        double jitteredMs = baseMs;
        if (jitterFactor > 0.0)
        {
            double sample = Math.Clamp(_randomUnitProvider(), 0.0, 1.0);
            double offset = ((sample * 2.0) - 1.0) * jitterFactor;
            jitteredMs = Math.Clamp(baseMs * (1.0 + offset), 1.0, _options.MaxBackoff.TotalMilliseconds);
        }

        TimeSpan delay = TimeSpan.FromMilliseconds(jitteredMs);
        _nextEligibleAt = utcNow + delay;
        return delay;
    }

    public void Reset()
    {
        _consecutiveFailures = 0;
        _nextEligibleAt = DateTimeOffset.MinValue;
    }
}
