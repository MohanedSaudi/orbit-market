using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Orbit.BuildingBlocks.Application.Idempotency;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Idempotency;
using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Idempotency;

[Collection(PostgresTestSuite.Name)]
[Trait("Category", "Integration")]
public sealed class PostgresIdempotencyStoreConcurrencyTests(PostgresFixture fixture)
{
    private const string SchemaName = "idempotency_test";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Concurrent_identical_requests_elect_single_winner_and_return_409_in_progress_to_all_others()
    {
        var clock = new TestTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        await EnsureSchemaAsync(clock, Ct);

        await using var dataSource = NpgsqlDataSource.Create(fixture.AdminConnectionString);
        var connectionFactory = new NpgsqlConnectionFactory(dataSource);
        var store = new PostgresIdempotencyStore(
            connectionFactory,
            SchemaName,
            clock,
            new IdempotencyOptions { TimeToLive = TimeSpan.FromHours(24), RetryAfterSeconds = 3 });

        var request = new IdempotencyRequest(
            "ordering:checkout:buyer-race",
            $"key-{Guid.NewGuid():N}",
            CanonicalJsonIdempotencyRequestHasher.Instance.ComputeHash(new CheckoutPayload("buyer-race", 500m, "key")));

        const int concurrency = 20;
        using var barrier = new Barrier(concurrency);

        Task<IdempotencyEntry<Result<CheckoutReceipt>>>[] tasks =
        [
            .. Enumerable.Range(0, concurrency).Select(_ => Task.Run(async () =>
            {
                barrier.SignalAndWait(Ct);
                return await store.TryBeginAsync<Result<CheckoutReceipt>>(request, Ct);
            }, Ct))
        ];

        IdempotencyEntry<Result<CheckoutReceipt>>[] entries = await Task.WhenAll(tasks);

        var winner = Assert.Single(entries, static e => e.Status == IdempotencyStatus.Started);
        Assert.NotEqual(Guid.Empty, winner.ReservationId);

        var inProgress = entries.Where(static e => e.Status == IdempotencyStatus.InProgress).ToArray();
        Assert.Equal(concurrency - 1, inProgress.Length);
        Assert.All(inProgress, entry => Assert.Equal(3, entry.RetryAfterSeconds));

        // Complete the winner and verify subsequent replay returns the exact serialized value.
        var receipt = new CheckoutReceipt(StronglyTypedId.NewGuid(clock), 500m, "EGP");
        await store.CompleteAsync(request, winner.ReservationId, Result.Success(receipt), Ct);

        var replay = await store.TryBeginAsync<Result<CheckoutReceipt>>(request, Ct);
        Assert.Equal(IdempotencyStatus.Completed, replay.Status);
        Assert.NotNull(replay.Response);
        Assert.True(replay.Response.IsSuccess);
        Assert.Equal(receipt, replay.Response.Value);
    }

    [Fact]
    public async Task Same_key_with_different_payload_hash_returns_payload_mismatch_both_in_progress_and_completed()
    {
        var clock = new TestTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        await EnsureSchemaAsync(clock, Ct);

        await using var dataSource = NpgsqlDataSource.Create(fixture.AdminConnectionString);
        var store = new PostgresIdempotencyStore(new NpgsqlConnectionFactory(dataSource), SchemaName, clock);

        string key = $"key-{Guid.NewGuid():N}";
        string hash1 = CanonicalJsonIdempotencyRequestHasher.Instance.ComputeHash(new CheckoutPayload("buyer-1", 100m, key));
        string hash2 = CanonicalJsonIdempotencyRequestHasher.Instance.ComputeHash(new CheckoutPayload("buyer-1", 999m, key));

        var req1 = new IdempotencyRequest("ordering:checkout:buyer-1", key, hash1);
        var req2 = new IdempotencyRequest("ordering:checkout:buyer-1", key, hash2);

        var begin = await store.TryBeginAsync<Result<CheckoutReceipt>>(req1, Ct);
        Assert.Equal(IdempotencyStatus.Started, begin.Status);

        var mismatchWhileInProgress = await store.TryBeginAsync<Result<CheckoutReceipt>>(req2, Ct);
        Assert.Equal(IdempotencyStatus.PayloadMismatch, mismatchWhileInProgress.Status);

        await store.CompleteAsync(req1, begin.ReservationId, Result.Success(new CheckoutReceipt(StronglyTypedId.NewGuid(clock), 100m, "EGP")), Ct);

        var mismatchAfterComplete = await store.TryBeginAsync<Result<CheckoutReceipt>>(req2, Ct);
        Assert.Equal(IdempotencyStatus.PayloadMismatch, mismatchAfterComplete.Status);
    }

    [Fact]
    public async Task Expired_keys_after_24h_are_atomically_reclaimed_by_single_concurrent_winner()
    {
        var clock = new TestTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        await EnsureSchemaAsync(clock, Ct);

        await using var dataSource = NpgsqlDataSource.Create(fixture.AdminConnectionString);
        var store = new PostgresIdempotencyStore(new NpgsqlConnectionFactory(dataSource), SchemaName, clock);

        string key = $"key-ttl-{Guid.NewGuid():N}";
        var initialRequest = new IdempotencyRequest(
            "ordering:checkout:buyer-ttl",
            key,
            CanonicalJsonIdempotencyRequestHasher.Instance.ComputeHash(new CheckoutPayload("buyer-ttl", 100m, key)));

        var first = await store.TryBeginAsync<Result<CheckoutReceipt>>(initialRequest, Ct);
        Assert.Equal(IdempotencyStatus.Started, first.Status);
        var firstReceipt = new CheckoutReceipt(StronglyTypedId.NewGuid(clock), 100m, "EGP");
        await store.CompleteAsync(initialRequest, first.ReservationId, Result.Success(firstReceipt), Ct);

        // 23h59m59s later -> still valid and replayed.
        clock.Advance(TimeSpan.FromHours(23) + TimeSpan.FromMinutes(59) + TimeSpan.FromSeconds(59));
        var beforeExpiry = await store.TryBeginAsync<Result<CheckoutReceipt>>(initialRequest, Ct);
        Assert.Equal(IdempotencyStatus.Completed, beforeExpiry.Status);
        Assert.Equal(firstReceipt, beforeExpiry.Response!.Value);

        // Advance past 24h TTL -> 20 concurrent requests with a brand-new payload compete to reclaim.
        clock.Advance(TimeSpan.FromSeconds(2));
        var newRequest = new IdempotencyRequest(
            "ordering:checkout:buyer-ttl",
            key,
            CanonicalJsonIdempotencyRequestHasher.Instance.ComputeHash(new CheckoutPayload("buyer-ttl", 777m, key)));

        const int concurrency = 20;
        using var barrier = new Barrier(concurrency);
        Task<IdempotencyEntry<Result<CheckoutReceipt>>>[] reclaimTasks =
        [
            .. Enumerable.Range(0, concurrency).Select(_ => Task.Run(async () =>
            {
                barrier.SignalAndWait(Ct);
                return await store.TryBeginAsync<Result<CheckoutReceipt>>(newRequest, Ct);
            }, Ct))
        ];

        var reclaimResults = await Task.WhenAll(reclaimTasks);
        var newWinner = Assert.Single(reclaimResults, static r => r.Status == IdempotencyStatus.Started);
        Assert.NotEqual(first.ReservationId, newWinner.ReservationId);
        Assert.Equal(concurrency - 1, reclaimResults.Count(static r => r.Status == IdempotencyStatus.InProgress));

        var secondReceipt = new CheckoutReceipt(StronglyTypedId.NewGuid(clock), 777m, "EGP");
        await store.CompleteAsync(newRequest, newWinner.ReservationId, Result.Success(secondReceipt), Ct);

        var replayNew = await store.TryBeginAsync<Result<CheckoutReceipt>>(newRequest, Ct);
        Assert.Equal(IdempotencyStatus.Completed, replayNew.Status);
        Assert.Equal(secondReceipt, replayNew.Response!.Value);
    }

    [Fact]
    public async Task Failed_business_result_with_validation_errors_and_void_result_round_trip_and_fault_release_allows_retry()
    {
        var clock = new TestTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        await EnsureSchemaAsync(clock, Ct);

        await using var dataSource = NpgsqlDataSource.Create(fixture.AdminConnectionString);
        var store = new PostgresIdempotencyStore(new NpgsqlConnectionFactory(dataSource), SchemaName, clock);

        // 1. Business failure with ValidationErrors round-trips cleanly.
        var failureRequest = new IdempotencyRequest("scope-fail", $"k-{Guid.NewGuid():N}", new string('a', 64));
        var failBegin = await store.TryBeginAsync<Result<CheckoutReceipt>>(failureRequest, Ct);
        var businessError = Error.Validation(
            "Checkout.InvalidCoupon",
            "Coupon expired.",
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["CouponCode"] = ["Expired"] });
        await store.CompleteAsync(failureRequest, failBegin.ReservationId, Result.Failure<CheckoutReceipt>(businessError), Ct);

        var failReplay = await store.TryBeginAsync<Result<CheckoutReceipt>>(failureRequest, Ct);
        Assert.Equal(IdempotencyStatus.Completed, failReplay.Status);
        Assert.True(failReplay.Response!.IsFailure);
        Assert.Equal(businessError, failReplay.Response.Error);

        // 2. Non-generic Result.Success() round-trips cleanly.
        var voidRequest = new IdempotencyRequest("scope-void", $"k-{Guid.NewGuid():N}", new string('b', 64));
        var voidBegin = await store.TryBeginAsync<Result>(voidRequest, Ct);
        await store.CompleteAsync(voidRequest, voidBegin.ReservationId, Result.Success(), Ct);

        var voidReplay = await store.TryBeginAsync<Result>(voidRequest, Ct);
        Assert.Equal(IdempotencyStatus.Completed, voidReplay.Status);
        Assert.True(voidReplay.Response!.IsSuccess);

        // 3. ReleaseAsync frees an InProgress reservation only when ReservationId matches.
        var releaseRequest = new IdempotencyRequest("scope-rel", $"k-{Guid.NewGuid():N}", new string('c', 64));
        var relBegin = await store.TryBeginAsync<Result>(releaseRequest, Ct);
        await store.ReleaseAsync(releaseRequest, Guid.CreateVersion7(), Ct); // Wrong reservation id -> ignored
        var stillInProgress = await store.TryBeginAsync<Result>(releaseRequest, Ct);
        Assert.Equal(IdempotencyStatus.InProgress, stillInProgress.Status);

        await store.ReleaseAsync(releaseRequest, relBegin.ReservationId, Ct); // Matching reservation id -> deleted
        var retryBegin = await store.TryBeginAsync<Result>(releaseRequest, Ct);
        Assert.Equal(IdempotencyStatus.Started, retryBegin.Status);
    }

    [Fact]
    public async Task End_to_end_dispatcher_pipeline_replays_from_postgres_and_purges_expired_records()
    {
        var clock = new TestTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        await EnsureSchemaAsync(clock, Ct);

        await using var dataSource = NpgsqlDataSource.Create(fixture.AdminConnectionString);
        var connectionFactory = new NpgsqlConnectionFactory(dataSource);
        var counter = new PgCommandCounter();

        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<IDbConnectionFactory>(connectionFactory);
        services.AddSingleton<IUnitOfWork, NoOpUnitOfWork>();
        services.AddSingleton(counter);
        services.AddOrbitDispatcher(options => options.RegisterServicesFromAssemblyContaining<PgIdempotentCheckout>());
        services.AddPostgresIdempotencyStore(SchemaName);

        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        string key = $"e2e-{Guid.NewGuid():N}";
        var command = new PgIdempotentCheckout("buyer-e2e", 320m, key);

        Guid orderId;
        await using (var scope1 = provider.CreateAsyncScope())
        {
            var r1 = await scope1.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(command, Ct);
            Assert.True(r1.IsSuccess);
            orderId = r1.Value.OrderId;
        }

        await using (var scope2 = provider.CreateAsyncScope())
        {
            var r2 = await scope2.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(command, Ct);
            Assert.True(r2.IsSuccess);
            Assert.Equal(orderId, r2.Value.OrderId);
            Assert.True(scope2.ServiceProvider.GetRequiredService<IIdempotencyExecutionContext>().WasReplayed);
        }

        Assert.Equal(1, counter.Count);

        // Advance past 24h and verify PurgeExpiredAsync cleans up the expired row.
        clock.Advance(TimeSpan.FromHours(25));
        var store = new PostgresIdempotencyStore(connectionFactory, SchemaName, clock);
        int purged = await store.PurgeExpiredAsync(100, Ct);
        Assert.True(purged >= 1);
    }

    private async Task EnsureSchemaAsync(TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        await using var adminConnection = await fixture.OpenAdminConnectionAsync(cancellationToken);
        await using (var schemaCmd = new NpgsqlCommand($"CREATE SCHEMA IF NOT EXISTS \"{SchemaName}\";", adminConnection))
        {
            await schemaCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var checkCmd = new NpgsqlCommand(
            $"SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = '{SchemaName}' AND table_name = 'idempotency_records')",
            adminConnection);
        if ((bool)(await checkCmd.ExecuteScalarAsync(cancellationToken))!)
        {
            return;
        }

        var options = new DbContextOptionsBuilder<IdempotencyTestDbContext>()
            .UseNpgsql(fixture.AdminConnectionString)
            .Options;
        await using var ctx = new IdempotencyTestDbContext(options, timeProvider);
        await TestSchemaBootstrapper.EnsureSchemaCreatedAsync(ctx, fixture.AdminConnectionString, cancellationToken);
    }

    private sealed class IdempotencyTestDbContext(
        DbContextOptions<IdempotencyTestDbContext> options,
        TimeProvider timeProvider) : ModuleDbContextBase(options, timeProvider)
    {
        public override string Schema => SchemaName;

        public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

        protected override void ConfigureModuleModel(ModelBuilder modelBuilder) =>
            modelBuilder.ApplyConfiguration(new IdempotencyRecordConfiguration());
    }

    private sealed class NoOpUnitOfWork : IUnitOfWork
    {
        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IUnitOfWorkTransaction>(new NoOpTransaction());

        private sealed class NoOpTransaction : IUnitOfWorkTransaction
        {
            public Task CommitAsync(CancellationToken cancellationToken) => Task.CompletedTask;

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}

internal sealed record CheckoutPayload(string BuyerId, decimal Amount, string IdempotencyKey) : IIdempotentCommand;

internal sealed record CheckoutReceipt(Guid OrderId, decimal Amount, string Currency);

internal sealed class PgCommandCounter
{
    private int _count;

    public int Count => Volatile.Read(ref _count);

    public void Increment() => Interlocked.Increment(ref _count);
}

internal sealed record PgIdempotentCheckout(string BuyerId, decimal Amount, string IdempotencyKey)
    : ICommand<CheckoutReceipt>, IIdempotentCommand
{
    public string IdempotencyScope => $"ordering:checkout:{BuyerId}";
}

internal sealed class PgIdempotentCheckoutHandler(PgCommandCounter counter, TimeProvider timeProvider)
    : ICommandHandler<PgIdempotentCheckout, CheckoutReceipt>
{
    public Task<Result<CheckoutReceipt>> HandleAsync(PgIdempotentCheckout request, CancellationToken cancellationToken)
    {
        counter.Increment();
        return Task.FromResult(Result.Success(new CheckoutReceipt(StronglyTypedId.NewGuid(timeProvider), request.Amount, "EGP")));
    }
}
