using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Idempotency;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Application.Tests.Idempotency;

public sealed class IdempotencyInProgressLeaseAndTransientFailureTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void IdempotencyOptions_DefaultInProgressTimeout_Is60Seconds()
    {
        IdempotencyOptions options = new();
        Assert.Equal(TimeSpan.FromSeconds(60), options.InProgressTimeout);
        Assert.Equal(TimeSpan.FromHours(24), options.TimeToLive);
    }

    [Theory]
    [InlineData(ErrorType.Conflict)]
    [InlineData(ErrorType.Failure)]
    public async Task IdempotencyBehavior_ReleasesReservationInsteadOfCaching_OnTransientErrors(ErrorType transientType)
    {
        RecordingIdempotencyStore store = new();
        TransientSampleCommandHandler handler = new(transientType);

        await using ServiceProvider sp = TestHost.Create(services =>
        {
            services.AddOrbitIdempotency();
            services.AddSingleton<IIdempotencyStore>(store);
            services.AddScoped<IRequestHandler<TransientSampleCommand, Result<string>>>(_ => handler);
        });

        // First attempt returns transient Conflict/Failure -> must ReleaseAsync (NOT CompleteAsync).
        await using (AsyncServiceScope s1 = sp.CreateAsyncScope())
        {
            Result<string> first = await s1.ServiceProvider.GetRequiredService<IDispatcher>()
                .SendAsync(new TransientSampleCommand("payload-1", "key-transient-1"), Ct);
            Assert.True(first.IsFailure);
            Assert.Equal(transientType, first.Error.Type);
        }

        Assert.Equal(1, store.ReleaseCalls);
        Assert.Equal(0, store.CompleteCalls);

        // Second attempt with the exact same Idempotency-Key retries and succeeds.
        await using (AsyncServiceScope s2 = sp.CreateAsyncScope())
        {
            Result<string> retry = await s2.ServiceProvider.GetRequiredService<IDispatcher>()
                .SendAsync(new TransientSampleCommand("payload-1", "key-transient-1"), Ct);
            Assert.True(retry.IsSuccess);
            Assert.Equal("ok-on-retry", retry.Value);
        }

        Assert.Equal(2, handler.Attempts);
        Assert.Equal(1, store.CompleteCalls);
    }

    [Fact]
    public async Task IdempotencyBehavior_StillCompletesAndReplays_DeterministicValidationError()
    {
        RecordingIdempotencyStore store = new();
        TransientSampleCommandHandler handler = new(ErrorType.Validation);

        await using ServiceProvider sp = TestHost.Create(services =>
        {
            services.AddOrbitIdempotency();
            services.AddSingleton<IIdempotencyStore>(store);
            services.AddScoped<IRequestHandler<TransientSampleCommand, Result<string>>>(_ => handler);
        });

        await using (AsyncServiceScope s1 = sp.CreateAsyncScope())
        {
            Result<string> first = await s1.ServiceProvider.GetRequiredService<IDispatcher>()
                .SendAsync(new TransientSampleCommand("payload-bad", "key-validation-1"), Ct);
            Assert.True(first.IsFailure);
            Assert.Equal(ErrorType.Validation, first.Error.Type);
        }

        Assert.Equal(0, store.ReleaseCalls);
        Assert.Equal(1, store.CompleteCalls);
    }

    private sealed record TransientSampleCommand(string Payload, string IdempotencyKey)
        : ICommand<string>, IIdempotentCommand;

    private sealed class TransientSampleCommandHandler(ErrorType firstErrorType)
        : ICommandHandler<TransientSampleCommand, string>
    {
        public int Attempts { get; private set; }

        public Task<Result<string>> HandleAsync(TransientSampleCommand request, CancellationToken cancellationToken)
        {
            Attempts++;
            if (Attempts == 1)
            {
                return Task.FromResult(Result.Failure<string>(new Error("Test.Transient", "Transient failure", firstErrorType)));
            }

            return Task.FromResult(Result.Success("ok-on-retry"));
        }
    }

    private sealed class RecordingIdempotencyStore : IIdempotencyStore
    {
        private readonly Dictionary<(string Scope, string Key), Result> _completed = [];
        public int CompleteCalls { get; private set; }
        public int ReleaseCalls { get; private set; }

        public Task<IdempotencyEntry<TResponse>> TryBeginAsync<TResponse>(IdempotencyRequest request, CancellationToken cancellationToken)
            where TResponse : Result
        {
            if (_completed.TryGetValue((request.Scope, request.Key), out Result? existing))
            {
                return Task.FromResult(IdempotencyEntry.Completed((TResponse)existing));
            }

            return Task.FromResult(IdempotencyEntry.Started<TResponse>(Guid.CreateVersion7()));
        }

        public Task CompleteAsync<TResponse>(IdempotencyRequest request, Guid reservationId, TResponse response, CancellationToken cancellationToken)
            where TResponse : Result
        {
            CompleteCalls++;
            _completed[(request.Scope, request.Key)] = response;
            return Task.CompletedTask;
        }

        public Task ReleaseAsync(IdempotencyRequest request, Guid reservationId, CancellationToken cancellationToken)
        {
            ReleaseCalls++;
            return Task.CompletedTask;
        }
    }
}
