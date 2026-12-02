namespace Orbit.Modules.Ordering.Domain.Tests;

internal sealed class FakeTimeProvider : TimeProvider
{
    private DateTimeOffset _utcNow;

    public FakeTimeProvider(DateTimeOffset? initialUtcNow = null)
    {
        _utcNow = (initialUtcNow ?? new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero)).ToUniversalTime();
    }

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);

    public void SetUtcNow(DateTimeOffset value) => _utcNow = value.ToUniversalTime();
}
