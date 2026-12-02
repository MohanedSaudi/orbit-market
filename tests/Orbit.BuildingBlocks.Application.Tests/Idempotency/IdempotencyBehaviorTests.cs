using System.Collections.Concurrent;
using System.Text.Json;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Idempotency;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Presentation.Idempotency;

namespace Orbit.BuildingBlocks.Application.Tests.Idempotency;

public sealed class IdempotencyBehaviorTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task First_execution_succeeds_and_replays_identical_payload_without_rerunning_handler()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));
        var store = new InMemoryIdempotencyStore(clock);
        var counter = new ExecutionCounter();

        await using var provider = CreateProvider(clock, store, counter);

        Guid firstId;
        await using (var scope1 = provider.CreateAsyncScope())
        {
            var result1 = await scope1.Dispatcher().SendAsync(
                new PlaceSampleOrder("buyer-1", 150.00m, new Dictionary<string, string> { ["b"] = "2", ["a"] = "1" }, "idem-001"),
                Ct);

            Assert.True(result1.IsSuccess);
            firstId = result1.Value.OrderId;
            var execCtx = scope1.ServiceProvider.GetRequiredService<IIdempotencyExecutionContext>();
            Assert.False(execCtx.WasReplayed);
            Assert.Equal("idem-001", execCtx.IdempotencyKey);
        }

        await using (var scope2 = provider.CreateAsyncScope())
        {
            // Different dictionary insertion order -> identical canonical SHA-256 hash.
            var result2 = await scope2.Dispatcher().SendAsync(
                new PlaceSampleOrder("buyer-1", 150.00m, new Dictionary<string, string> { ["a"] = "1", ["b"] = "2" }, "idem-001"),
                Ct);

            Assert.True(result2.IsSuccess);
            Assert.Equal(firstId, result2.Value.OrderId);
            var execCtx = scope2.ServiceProvider.GetRequiredService<IIdempotencyExecutionContext>();
            Assert.True(execCtx.WasReplayed);
        }

        Assert.Equal(1, counter.Count);
        Assert.Equal(1, provider.GetRequiredService<FakeUnitOfWork>().Commits);
    }

    [Fact]
    public async Task Concurrent_request_while_in_progress_returns_409_conflict_with_retry_after()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));
        var store = new InMemoryIdempotencyStore(clock, retryAfterSeconds: 5);
        var counter = new ExecutionCounter();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var provider = CreateProvider(clock, store, counter, new HandlerGate(entered, release));

        var command = new PlaceSampleOrder("buyer-1", 200m, new Dictionary<string, string> { ["sku"] = "A" }, "idem-concurrent");

        var firstTask = Task.Run(async () =>
        {
            await using var scope = provider.CreateAsyncScope();
            return await scope.Dispatcher().SendAsync(command, Ct);
        }, Ct);

        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);

        await using (var scope2 = provider.CreateAsyncScope())
        {
            var secondResult = await scope2.Dispatcher().SendAsync(command, Ct);

            Assert.True(secondResult.IsFailure);
            Assert.Equal(IdempotencyErrors.InProgressCode, secondResult.Error.Code);
            Assert.Equal(ErrorType.Conflict, secondResult.Error.Type);

            var execCtx = scope2.ServiceProvider.GetRequiredService<IIdempotencyExecutionContext>();
            Assert.Equal(5, execCtx.RetryAfterSeconds);

            var (statusCode, retryAfter, problem) = await ExecuteHttpResultAsync(
                secondResult.ToIdempotentProblemResult(CreateHttpContext(scope2.ServiceProvider)));
            Assert.Equal(StatusCodes.Status409Conflict, statusCode);
            Assert.Equal("5", retryAfter);
            Assert.Equal(IdempotencyErrors.InProgressCode, problem.Extensions[ProblemDetailsMapper.CodeKey]?.ToString());
        }

        release.SetResult();
        var firstResult = await firstTask;
        Assert.True(firstResult.IsSuccess);
        Assert.Equal(1, counter.Count);
    }

    [Fact]
    public async Task Same_key_with_different_payload_hash_returns_422_unprocessable_entity()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));
        var store = new InMemoryIdempotencyStore(clock);
        var counter = new ExecutionCounter();

        await using var provider = CreateProvider(clock, store, counter);

        await using (var scope1 = provider.CreateAsyncScope())
        {
            var first = await scope1.Dispatcher().SendAsync(
                new PlaceSampleOrder("buyer-1", 100m, new Dictionary<string, string> { ["sku"] = "A" }, "idem-mismatch"),
                Ct);
            Assert.True(first.IsSuccess);
        }

        await using (var scope2 = provider.CreateAsyncScope())
        {
            var mismatch = await scope2.Dispatcher().SendAsync(
                new PlaceSampleOrder("buyer-1", 999m, new Dictionary<string, string> { ["sku"] = "A" }, "idem-mismatch"),
                Ct);

            Assert.True(mismatch.IsFailure);
            Assert.Equal(IdempotencyErrors.PayloadMismatchCode, mismatch.Error.Code);
            Assert.Equal(ErrorType.Validation, mismatch.Error.Type);

            var (statusCode, _, problem) = await ExecuteHttpResultAsync(
                mismatch.ToIdempotentProblemResult(CreateHttpContext(scope2.ServiceProvider)));
            Assert.Equal(StatusCodes.Status422UnprocessableEntity, statusCode);
            Assert.Equal(IdempotencyErrors.PayloadMismatchCode, problem.Extensions[ProblemDetailsMapper.CodeKey]?.ToString());
        }

        Assert.Equal(1, counter.Count);
    }

    [Fact]
    public async Task Key_older_than_24_hours_via_time_provider_expires_cleanly_and_can_be_reused()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));
        var store = new InMemoryIdempotencyStore(clock);
        var counter = new ExecutionCounter();

        await using var provider = CreateProvider(clock, store, counter);

        Guid firstOrderId;
        await using (var scope1 = provider.CreateAsyncScope())
        {
            var first = await scope1.Dispatcher().SendAsync(
                new PlaceSampleOrder("buyer-1", 100m, new Dictionary<string, string> { ["sku"] = "A" }, "idem-ttl"),
                Ct);
            Assert.True(first.IsSuccess);
            firstOrderId = first.Value.OrderId;
        }

        // Just before 24h -> still replays.
        clock.Advance(TimeSpan.FromHours(23) + TimeSpan.FromMinutes(59) + TimeSpan.FromSeconds(59));
        await using (var scope2 = provider.CreateAsyncScope())
        {
            var replay = await scope2.Dispatcher().SendAsync(
                new PlaceSampleOrder("buyer-1", 100m, new Dictionary<string, string> { ["sku"] = "A" }, "idem-ttl"),
                Ct);
            Assert.True(replay.IsSuccess);
            Assert.Equal(firstOrderId, replay.Value.OrderId);
        }

        Assert.Equal(1, counter.Count);

        // Cross 24h -> key expires and accepts even a brand-new payload.
        clock.Advance(TimeSpan.FromSeconds(2));
        await using (var scope3 = provider.CreateAsyncScope())
        {
            var fresh = await scope3.Dispatcher().SendAsync(
                new PlaceSampleOrder("buyer-1", 250m, new Dictionary<string, string> { ["sku"] = "B" }, "idem-ttl"),
                Ct);
            Assert.True(fresh.IsSuccess);
            Assert.NotEqual(firstOrderId, fresh.Value.OrderId);
            Assert.False(scope3.ServiceProvider.GetRequiredService<IIdempotencyExecutionContext>().WasReplayed);
        }

        Assert.Equal(2, counter.Count);
    }

    [Fact]
    public async Task Same_key_across_different_scopes_executes_independently()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));
        var store = new InMemoryIdempotencyStore(clock);
        var counter = new ExecutionCounter();

        await using var provider = CreateProvider(clock, store, counter);

        await using var scope = provider.CreateAsyncScope();
        var buyer1 = await scope.Dispatcher().SendAsync(
            new PlaceSampleOrder("buyer-1", 50m, new Dictionary<string, string>(), "shared-key"),
            Ct);
        var buyer2 = await scope.Dispatcher().SendAsync(
            new PlaceSampleOrder("buyer-2", 75m, new Dictionary<string, string>(), "shared-key"),
            Ct);

        Assert.True(buyer1.IsSuccess);
        Assert.True(buyer2.IsSuccess);
        Assert.NotEqual(buyer1.Value.OrderId, buyer2.Value.OrderId);
        Assert.Equal(2, counter.Count);
    }

    [Fact]
    public async Task Missing_or_invalid_idempotency_key_is_rejected_before_store()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));
        var store = new InMemoryIdempotencyStore(clock);
        var counter = new ExecutionCounter();

        await using var provider = CreateProvider(clock, store, counter);
        await using var scope = provider.CreateAsyncScope();

        var blank = await scope.Dispatcher().SendAsync(
            new PlaceSampleOrder("buyer-1", 50m, new Dictionary<string, string>(), "   "),
            Ct);
        Assert.True(blank.IsFailure);
        Assert.Equal(IdempotencyErrors.MissingKeyCode, blank.Error.Code);

        var tooLong = await scope.Dispatcher().SendAsync(
            new PlaceSampleOrder("buyer-1", 50m, new Dictionary<string, string>(), new string('k', IdempotencyOptions.MaxKeyLength + 1)),
            Ct);
        Assert.True(tooLong.IsFailure);
        Assert.Equal(IdempotencyErrors.InvalidKeyCode, tooLong.Error.Code);
        Assert.Equal(0, counter.Count);
    }

    [Fact]
    public void Http_header_extraction_validates_presence_cardinality_length_and_control_chars()
    {
        var missingContext = new DefaultHttpContext();
        var missing = missingContext.Request.GetIdempotencyKey();
        Assert.True(missing.IsFailure);
        Assert.Equal(IdempotencyErrors.MissingKeyCode, missing.Error.Code);

        var multiContext = new DefaultHttpContext();
        multiContext.Request.Headers.Append(IdempotencyHttpHeaders.HeaderName, "k1");
        multiContext.Request.Headers.Append(IdempotencyHttpHeaders.HeaderName, "k2");
        var multi = multiContext.Request.GetIdempotencyKey();
        Assert.True(multi.IsFailure);
        Assert.Equal(IdempotencyErrors.InvalidKeyCode, multi.Error.Code);

        var controlContext = new DefaultHttpContext();
        controlContext.Request.Headers[IdempotencyHttpHeaders.HeaderName] = "bad\r\nkey";
        var control = controlContext.Request.GetIdempotencyKey();
        Assert.True(control.IsFailure);
        Assert.Equal(IdempotencyErrors.InvalidKeyCode, control.Error.Code);

        var validContext = new DefaultHttpContext();
        validContext.Request.Headers[IdempotencyHttpHeaders.HeaderName] = "  order-key-123  ";
        var valid = validContext.Request.GetIdempotencyKey();
        Assert.True(valid.IsSuccess);
        Assert.Equal("order-key-123", valid.Value);
    }

    [Fact]
    public void Canonical_hasher_ignores_idempotency_metadata_and_property_order_but_detects_payload_changes()
    {
        var hasher = CanonicalJsonIdempotencyRequestHasher.Instance;
        var a = new PlaceSampleOrder("buyer-1", 42.50m, new Dictionary<string, string> { ["z"] = "last", ["a"] = "first" }, "key-1");
        var b = new PlaceSampleOrder("buyer-1", 42.50m, new Dictionary<string, string> { ["a"] = "first", ["z"] = "last" }, "key-2");
        var c = new PlaceSampleOrder("buyer-1", 42.51m, new Dictionary<string, string> { ["a"] = "first", ["z"] = "last" }, "key-1");

        string hashA = hasher.ComputeHash(a);
        string hashB = hasher.ComputeHash(b);
        string hashC = hasher.ComputeHash(c);

        Assert.Equal(64, hashA.Length);
        Assert.Equal(hashA, hashB);
        Assert.NotEqual(hashA, hashC);
    }

    [Fact]
    public void Apply_idempotency_response_headers_emits_key_replayed_and_retry_after()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));
        var store = new InMemoryIdempotencyStore(clock);
        var counter = new ExecutionCounter();
        using var provider = CreateProvider(clock, store, counter);
        using var scope = provider.CreateScope();

        var execCtx = scope.ServiceProvider.GetRequiredService<IIdempotencyExecutionContext>();
        execCtx.Record("idem-hdr-1", wasReplayed: true, retryAfterSeconds: null);

        var replayResponse = new DefaultHttpContext().Response;
        replayResponse.ApplyIdempotencyResponseHeaders(execCtx);
        Assert.Equal("idem-hdr-1", replayResponse.Headers[IdempotencyHttpHeaders.HeaderName].ToString());
        Assert.Equal("true", replayResponse.Headers[IdempotencyHttpHeaders.ReplayedHeaderName].ToString());
        Assert.False(replayResponse.Headers.ContainsKey(IdempotencyHttpHeaders.RetryAfterHeaderName));

        execCtx.Record("idem-hdr-2", wasReplayed: false, retryAfterSeconds: 4);
        var conflictResponse = new DefaultHttpContext().Response;
        conflictResponse.ApplyIdempotencyResponseHeaders(execCtx);
        Assert.Equal("4", conflictResponse.Headers[IdempotencyHttpHeaders.RetryAfterHeaderName].ToString());
        Assert.False(conflictResponse.Headers.ContainsKey(IdempotencyHttpHeaders.ReplayedHeaderName));
    }

    private static ServiceProvider CreateProvider(
        TimeProvider timeProvider,
        IIdempotencyStore store,
        ExecutionCounter counter,
        HandlerGate? gate = null)
    {
        return TestHost.Create(services =>
        {
            services.AddSingleton(timeProvider);
            services.AddSingleton(store);
            services.AddSingleton(counter);
            if (gate is not null)
            {
                services.AddSingleton(gate);
            }

            services.AddOrbitIdempotency();
        });
    }

    private static DefaultHttpContext CreateHttpContext(IServiceProvider serviceProvider) =>
        new()
        {
            RequestServices = serviceProvider,
            Response = { Body = new MemoryStream() }
        };

    private static async Task<(int StatusCode, string? RetryAfter, ProblemDetails Problem)> ExecuteHttpResultAsync(IResult httpResult)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        await using var sp = services.BuildServiceProvider();
        var httpContext = new DefaultHttpContext
        {
            RequestServices = sp,
            Response = { Body = new MemoryStream() }
        };

        await httpResult.ExecuteAsync(httpContext);
        httpContext.Response.Body.Position = 0;
        var problem = await JsonSerializer.DeserializeAsync<ProblemDetails>(httpContext.Response.Body, cancellationToken: Ct);
        Assert.NotNull(problem);
        return (httpContext.Response.StatusCode, httpContext.Response.Headers.RetryAfter.ToString(), problem);
    }

    private sealed class AdjustableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow.ToUniversalTime();

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private sealed class InMemoryIdempotencyStore(TimeProvider timeProvider, int retryAfterSeconds = IdempotencyOptions.DefaultRetryAfterSeconds)
        : IIdempotencyStore
    {
        private readonly ConcurrentDictionary<(string Scope, string Key), EntryState> _entries = new();
        private readonly Lock _gate = new();

        public Task<IdempotencyEntry<TResponse>> TryBeginAsync<TResponse>(IdempotencyRequest request, CancellationToken cancellationToken)
            where TResponse : Result
        {
            lock (_gate)
            {
                var now = timeProvider.GetUtcNow();
                var lookup = (request.Scope, request.Key);

                if (_entries.TryGetValue(lookup, out var existing) && existing.ExpiresAt > now)
                {
                    if (!string.Equals(existing.RequestHash, request.RequestHash, StringComparison.Ordinal))
                    {
                        return Task.FromResult(IdempotencyEntry.PayloadMismatch<TResponse>());
                    }

                    if (!existing.IsCompleted)
                    {
                        return Task.FromResult(IdempotencyEntry.InProgress<TResponse>(retryAfterSeconds));
                    }

                    return Task.FromResult(IdempotencyEntry.Completed((TResponse)existing.Response!));
                }

                var reservationId = StronglyTypedId.NewGuid(timeProvider);
                _entries[lookup] = new EntryState(
                    reservationId,
                    request.RequestHash,
                    IsCompleted: false,
                    Response: null,
                    ExpiresAt: now.Add(IdempotencyOptions.DefaultTimeToLive));

                return Task.FromResult(IdempotencyEntry.Started<TResponse>(reservationId));
            }
        }

        public Task CompleteAsync<TResponse>(IdempotencyRequest request, Guid reservationId, TResponse response, CancellationToken cancellationToken)
            where TResponse : Result
        {
            lock (_gate)
            {
                var lookup = (request.Scope, request.Key);
                if (_entries.TryGetValue(lookup, out var existing) && existing.ReservationId == reservationId && !existing.IsCompleted)
                {
                    _entries[lookup] = existing with
                    {
                        IsCompleted = true,
                        Response = response,
                        ExpiresAt = timeProvider.GetUtcNow().Add(IdempotencyOptions.DefaultTimeToLive)
                    };
                }
            }

            return Task.CompletedTask;
        }

        public Task ReleaseAsync(IdempotencyRequest request, Guid reservationId, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var lookup = (request.Scope, request.Key);
                if (_entries.TryGetValue(lookup, out var existing) && existing.ReservationId == reservationId && !existing.IsCompleted)
                {
                    _entries.TryRemove(lookup, out _);
                }
            }

            return Task.CompletedTask;
        }

        private sealed record EntryState(
            Guid ReservationId,
            string RequestHash,
            bool IsCompleted,
            Result? Response,
            DateTimeOffset ExpiresAt);
    }
}

internal sealed class ExecutionCounter
{
    private int _count;

    public int Count => Volatile.Read(ref _count);

    public int Increment() => Interlocked.Increment(ref _count);
}

internal sealed class HandlerGate(TaskCompletionSource entered, TaskCompletionSource release)
{
    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        entered.TrySetResult();
        await release.Task.WaitAsync(cancellationToken);
    }
}

internal sealed record SampleOrderReceipt(Guid OrderId, decimal Total);

internal sealed record PlaceSampleOrder(
    string BuyerId,
    decimal Total,
    IReadOnlyDictionary<string, string> Metadata,
    string IdempotencyKey) : ICommand<SampleOrderReceipt>, IIdempotentCommand
{
    public string IdempotencyScope => $"ordering:checkout:{BuyerId}";
}

internal sealed class PlaceSampleOrderHandler(
    ExecutionCounter counter,
    TimeProvider timeProvider,
    HandlerGate? gate = null) : ICommandHandler<PlaceSampleOrder, SampleOrderReceipt>
{
    public async Task<Result<SampleOrderReceipt>> HandleAsync(PlaceSampleOrder request, CancellationToken cancellationToken)
    {
        counter.Increment();
        if (gate is not null)
        {
            await gate.WaitAsync(cancellationToken);
        }

        return Result.Success(new SampleOrderReceipt(StronglyTypedId.NewGuid(timeProvider), request.Total));
    }
}
