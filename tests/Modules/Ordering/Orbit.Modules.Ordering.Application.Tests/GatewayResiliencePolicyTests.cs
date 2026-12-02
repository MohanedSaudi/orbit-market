using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Infrastructure.Gateways;

namespace Orbit.Modules.Ordering.Application.Tests;

public sealed class GatewayResiliencePolicyTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ExecuteAsync_OpensCircuitAfterThresholdAndClosesAfterBreakDuration()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(BaseTime);
        var options = new OrderingGatewayOptions
        {
            Timeout = TimeSpan.FromSeconds(5),
            CircuitBreakerFailureThreshold = 2,
            CircuitBreakerBreakDuration = TimeSpan.FromSeconds(30),
        };
        var policy = new GatewayResiliencePolicy(options, clock);

        int invocations = 0;

        Result<string> first = await policy.ExecuteAsync<string>(
            "Payments",
            _ =>
            {
                invocations++;
                throw new HttpRequestException("Upstream down");
            },
            ct);
        Assert.True(first.IsFailure);

        Result<string> second = await policy.ExecuteAsync<string>(
            "Payments",
            _ =>
            {
                invocations++;
                throw new HttpRequestException("Upstream down");
            },
            ct);
        Assert.True(second.IsFailure);

        // Circuit is now open: third call short-circuits without invoking delegate
        Result<string> third = await policy.ExecuteAsync<string>(
            "Payments",
            _ =>
            {
                invocations++;
                return Task.FromResult("ok");
            },
            ct);
        Assert.True(third.IsFailure);
        Assert.Equal("Checkout.GatewayUnavailable", third.Error.Code);
        Assert.Equal(2, invocations);

        // Advance past break duration -> half-open probe succeeds and closes circuit
        clock.Advance(TimeSpan.FromSeconds(31));
        Result<string> recovered = await policy.ExecuteAsync(
            "Payments",
            _ =>
            {
                invocations++;
                return Task.FromResult("recovered");
            },
            ct);
        Assert.True(recovered.IsSuccess);
        Assert.Equal("recovered", recovered.Value);
        Assert.Equal(3, invocations);
    }

    [Fact]
    public async Task ExecuteAsync_TimesOutSlowOperation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(BaseTime);
        var options = new OrderingGatewayOptions
        {
            Timeout = TimeSpan.FromMilliseconds(50),
            CircuitBreakerFailureThreshold = 5,
            CircuitBreakerBreakDuration = TimeSpan.FromSeconds(10),
        };
        var policy = new GatewayResiliencePolicy(options, clock);

        Result<string> result = await policy.ExecuteAsync(
            "Inventory",
            async token =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
                return "too-late";
            },
            ct);

        Assert.True(result.IsFailure);
        Assert.Equal("Checkout.GatewayUnavailable", result.Error.Code);
    }
}
