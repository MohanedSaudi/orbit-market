using Orbit.EndToEnd.IntegrationTests.Fixtures;

namespace Orbit.EndToEnd.IntegrationTests;

public sealed class EndToEndRegistrationSanityTests
{
    [Fact]
    public void MutableTimeProvider_Advances14DayReturnWindowDeterministically()
    {
        DateTimeOffset start = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
        MutableTimeProvider clock = new(start);

        clock.Advance(TimeSpan.FromDays(13));
        Assert.Equal(start.AddDays(13), clock.GetUtcNow());

        clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(start.AddDays(14), clock.GetUtcNow());

        clock.SetUtcNow(start);
        Assert.Equal(start, clock.GetUtcNow());
    }
}
