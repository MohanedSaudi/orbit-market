using System.Diagnostics.Metrics;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Application.Reservations.DomainEventHandlers;
using Orbit.Modules.Inventory.Application.Reservations.ExpireReservations;
using Orbit.Modules.Inventory.Application.StockItems.DomainEventHandlers;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Domain.Reservations;
using Orbit.Modules.Inventory.Domain.Reservations.Events;
using Orbit.Modules.Inventory.Domain.StockItems;
using Orbit.Modules.Inventory.Domain.StockItems.Events;
using Orbit.Modules.Inventory.Infrastructure.Jobs;

namespace Orbit.Modules.Inventory.Application.Tests.Reservations;

public sealed class ExpireReservationsTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ExpireReservationsValidator_ValidatesBatchSizeBounds()
    {
        ExpireReservationsCommandValidator validator = new();

        Assert.False(validator.Validate(new ExpireReservationsCommand(0)).IsValid);
        Assert.False(validator.Validate(new ExpireReservationsCommand(-5)).IsValid);
        Assert.False(validator.Validate(new ExpireReservationsCommand(1001)).IsValid);

        Assert.True(validator.Validate(new ExpireReservationsCommand(1)).IsValid);
        Assert.True(validator.Validate(new ExpireReservationsCommand(100)).IsValid);
        Assert.True(validator.Validate(new ExpireReservationsCommand(1000)).IsValid);
    }

    [Fact]
    public async Task ExpireReservationsHandler_WhenOlderThan10m_ExpiresBatchAggregatesStockReleaseAndRaisesEvents()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeAtomicStockUpdater updater = new();
        StockItemId itemA = StockItemId.New(clock);
        StockItemId itemB = StockItemId.New(clock);
        SkuId skuA = SkuId.From(Guid.Parse("00000001-0000-7000-8000-000000000001"));
        SkuId skuB = SkuId.From(Guid.Parse("00000002-0000-7000-8000-000000000002"));

        Reservation r1 = Reservation.Create(
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            [(itemA, skuA, Quantity.CreatePositive(2).Value), (itemB, skuB, Quantity.CreatePositive(1).Value)],
            clock).Value;
        Reservation r2 = Reservation.Create(
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            [(itemA, skuA, Quantity.CreatePositive(3).Value)],
            clock).Value;
        r1.ClearDomainEvents();
        r2.ClearDomainEvents();

        // Advance past the 10-minute reservation TTL
        clock.Advance(TimeSpan.FromMinutes(10).Add(TimeSpan.FromSeconds(1)));

        StubBatchClaimer claimer = new([r1, r2]);
        ExpireReservationsCommandHandler handler = new(
            claimer,
            updater,
            clock,
            NullLogger<ExpireReservationsCommandHandler>.Instance);

        Result<ExpireReservationsResult> result = await handler.HandleAsync(
            new ExpireReservationsCommand(BatchSize: 50),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Value.ExpiredCount);
        Assert.Equal(6, result.Value.UnitsReleased);
        Assert.Equal(clock.GetUtcNow(), claimer.LastAsOfUtc);
        Assert.Equal(50, claimer.LastBatchSize);

        Assert.Equal(ReservationStatus.Expired, r1.Status);
        Assert.Equal(ReservationStatus.Expired, r2.Status);
        Assert.Equal(clock.GetUtcNow(), r1.ExpiredAt);
        Assert.Equal(clock.GetUtcNow(), r2.ExpiredAt);
        Assert.Single(r1.DomainEvents.OfType<ReservationExpiredDomainEvent>());
        Assert.Single(r2.DomainEvents.OfType<ReservationExpiredDomainEvent>());

        // Aggregated single release call across the batch (skuA = 2+3=5, skuB = 1) in deterministic SkuId ASC order
        IReadOnlyCollection<AtomicStockItemLine> releaseCall = Assert.Single(updater.ReleaseCalls);
        AtomicStockItemLine[] lines = [.. releaseCall];
        Assert.Equal(2, lines.Length);
        Assert.Equal(skuA, lines[0].SkuId);
        Assert.Equal(5, lines[0].Quantity.Value);
        Assert.Equal(skuB, lines[1].SkuId);
        Assert.Equal(1, lines[1].Quantity.Value);
    }

    [Fact]
    public async Task ExpireReservationsHandler_SkipsNotYetExpiredOrNonActiveReservations()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeAtomicStockUpdater updater = new();
        StockItemId itemId = StockItemId.New(clock);
        SkuId skuId = SkuId.From(Guid.CreateVersion7(BaseTime));

        Reservation notYetExpired = Reservation.Create(
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            [(itemId, skuId, Quantity.CreatePositive(2).Value)],
            clock).Value;
        Reservation alreadyCommitted = Reservation.Create(
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            [(itemId, skuId, Quantity.CreatePositive(1).Value)],
            clock).Value;
        Assert.True(alreadyCommitted.Commit(clock).IsSuccess);
        notYetExpired.ClearDomainEvents();
        alreadyCommitted.ClearDomainEvents();

        // Still 1 second before 10m TTL
        clock.Advance(TimeSpan.FromMinutes(9).Add(TimeSpan.FromSeconds(59)));

        StubBatchClaimer claimer = new([notYetExpired, alreadyCommitted]);
        ExpireReservationsCommandHandler handler = new(
            claimer,
            updater,
            clock,
            NullLogger<ExpireReservationsCommandHandler>.Instance);

        Result<ExpireReservationsResult> result = await handler.HandleAsync(
            new ExpireReservationsCommand(BatchSize: 10),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, result.Value.ExpiredCount);
        Assert.Equal(0, result.Value.UnitsReleased);
        Assert.Equal(ReservationStatus.Active, notYetExpired.Status);
        Assert.Equal(ReservationStatus.Committed, alreadyCommitted.Status);
        Assert.Empty(updater.ReleaseCalls);
    }

    [Fact]
    public async Task ExpireReservationsHandler_WhenBatchEmpty_ReturnsZeroWithoutTouchingStock()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeAtomicStockUpdater updater = new();
        StubBatchClaimer claimer = new([]);

        ExpireReservationsCommandHandler handler = new(
            claimer,
            updater,
            clock,
            NullLogger<ExpireReservationsCommandHandler>.Instance);

        Result<ExpireReservationsResult> result = await handler.HandleAsync(
            new ExpireReservationsCommand(BatchSize: 100),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, result.Value.ExpiredCount);
        Assert.Equal(0, result.Value.UnitsReleased);
        Assert.Empty(updater.ReleaseCalls);
    }

    [Fact]
    public async Task ExpireReservationsHandler_WhenAtomicReleaseFails_ReturnsFailureForRollback()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeAtomicStockUpdater updater = new()
        {
            OnRelease = _ => StockErrors.InsufficientReservedStock,
        };
        Reservation expired = Reservation.Create(
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            [(StockItemId.New(clock), SkuId.From(Guid.CreateVersion7(BaseTime)), Quantity.CreatePositive(2).Value)],
            clock).Value;
        clock.Advance(TimeSpan.FromMinutes(10));

        ExpireReservationsCommandHandler handler = new(
            new StubBatchClaimer([expired]),
            updater,
            clock,
            NullLogger<ExpireReservationsCommandHandler>.Instance);

        Result<ExpireReservationsResult> result = await handler.HandleAsync(
            new ExpireReservationsCommand(BatchSize: 25),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(StockErrors.InsufficientReservedStock, result.Error);
    }

    [Fact]
    public async Task ReservationExpiredDomainEventHandler_EnqueuesStableOutboxEvent()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeInventoryOutbox outbox = new();
        ReservationId reservationId = ReservationId.New(clock);
        Guid orderGroupId = Guid.CreateVersion7(BaseTime);

        ReservationExpiredDomainEvent domainEvent = new(reservationId, orderGroupId, clock);
        ReservationExpiredDomainEventHandler handler = new(outbox);

        await handler.HandleAsync(
            new DomainEventNotification<ReservationExpiredDomainEvent>(domainEvent),
            TestContext.Current.CancellationToken);

        EnqueuedOutboxRecord record = Assert.Single(outbox.Messages);
        Assert.Equal(domainEvent.EventId, record.EventId);
        Assert.Equal(InventoryEventTypes.ReservationExpired, record.EventType);
        Assert.Equal(1, record.Version);
        Assert.Equal(BaseTime, record.OccurredAt);
        Assert.Equal(reservationId.Value.ToString("D"), record.AggregateId);

        ReservationExpiredIntegrationEvent payload = Assert.IsType<ReservationExpiredIntegrationEvent>(record.Payload);
        Assert.Equal(reservationId.Value, payload.ReservationId);
        Assert.Equal(orderGroupId, payload.OrderGroupId);
    }

    [Fact]
    public async Task PostgresExpiredReservationBatchClaimer_EnforcesTransactionAndForUpdateSkipLockedSql()
    {
        FakeTimeProvider clock = new(BaseTime);
        Reservation reservation = Reservation.Create(
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            [(StockItemId.New(clock), SkuId.From(Guid.CreateVersion7(BaseTime)), Quantity.CreatePositive(1).Value)],
            clock).Value;

        SpyExpiredReservationSqlSession session = new()
        {
            HasActiveTransaction = false,
        };
        PostgresExpiredReservationBatchClaimer claimer = new(session);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            claimer.ClaimExpiredBatchAsync(BaseTime.AddMinutes(10), 100, TestContext.Current.CancellationToken));

        // Empty lock result short-circuits aggregate loading
        session.HasActiveTransaction = true;
        session.LockedIdsToReturn = [];
        IReadOnlyList<Reservation> empty = await claimer.ClaimExpiredBatchAsync(
            BaseTime.AddMinutes(10),
            100,
            TestContext.Current.CancellationToken);
        Assert.Empty(empty);
        Assert.Equal(0, session.LoadCalls);

        // Non-empty lock result uses FOR UPDATE SKIP LOCKED and loads matching aggregates
        session.LockedIdsToReturn = [reservation.Id.Value];
        session.ReservationsById[reservation.Id] = reservation;

        IReadOnlyList<Reservation> claimed = await claimer.ClaimExpiredBatchAsync(
            BaseTime.AddMinutes(10),
            50,
            TestContext.Current.CancellationToken);

        Reservation single = Assert.Single(claimed);
        Assert.Equal(reservation.Id, single.Id);
        Assert.Equal(1, session.LoadCalls);
        Assert.Contains("FROM inventory.reservations", session.LastSql, StringComparison.Ordinal);
        Assert.Contains("status = 'Active'", session.LastSql, StringComparison.Ordinal);
        Assert.Contains("expires_at <= @AsOfUtc", session.LastSql, StringComparison.Ordinal);
        Assert.Contains("ORDER BY expires_at ASC, id ASC", session.LastSql, StringComparison.Ordinal);
        Assert.Contains("LIMIT @BatchSize", session.LastSql, StringComparison.Ordinal);
        Assert.Contains("FOR UPDATE SKIP LOCKED", session.LastSql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExpireReservationsJob_LoopsAcrossFreshScopesUntilPartialBatch_AndRespectsMaxBatchesCap()
    {
        Queue<Result<ExpireReservationsResult>> batchResponses = new(
        [
            Result.Success(new ExpireReservationsResult(ExpiredCount: 2, UnitsReleased: 5)),
            Result.Success(new ExpireReservationsResult(ExpiredCount: 2, UnitsReleased: 4)),
            Result.Success(new ExpireReservationsResult(ExpiredCount: 1, UnitsReleased: 2)),
        ]);

        int scopesCreated = 0;
        ServiceCollection services = new();
        services.AddScoped<IDispatcher>(_ =>
        {
            scopesCreated++;
            return new StubDispatcher
            {
                OnSend = (req, _) =>
                {
                    ExpireReservationsCommand cmd = Assert.IsType<ExpireReservationsCommand>(req);
                    Assert.Equal(2, cmd.BatchSize);
                    return Task.FromResult<object>(batchResponses.Dequeue());
                },
            };
        });

        await using ServiceProvider provider = services.BuildServiceProvider();
        ExpireReservationsJob job = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new ExpireReservationsOptions { BatchSize = 2, MaxBatchesPerRun = 10 },
            NullLogger<ExpireReservationsJob>.Instance);

        ExpireReservationsJobResult summary = await job.ExecuteAsync(TestContext.Current.CancellationToken);

        Assert.Equal(5, summary.TotalExpired);
        Assert.Equal(11, summary.TotalUnitsReleased);
        Assert.Equal(3, summary.BatchesExecuted);
        Assert.Equal(3, scopesCreated);

        // MaxBatchesPerRun ceiling stops even when batches remain full
        int cappedBatches = 0;
        ServiceCollection cappedServices = new();
        cappedServices.AddScoped<IDispatcher>(_ => new StubDispatcher
        {
            OnSend = (_, _) =>
            {
                cappedBatches++;
                return Task.FromResult<object>(Result.Success(new ExpireReservationsResult(2, 2)));
            },
        });

        await using ServiceProvider cappedProvider = cappedServices.BuildServiceProvider();
        ExpireReservationsJob cappedJob = new(
            cappedProvider.GetRequiredService<IServiceScopeFactory>(),
            new ExpireReservationsOptions { BatchSize = 2, MaxBatchesPerRun = 2 },
            NullLogger<ExpireReservationsJob>.Instance);

        ExpireReservationsJobResult cappedResult = await cappedJob.ExecuteAsync(TestContext.Current.CancellationToken);
        Assert.Equal(4, cappedResult.TotalExpired);
        Assert.Equal(2, cappedResult.BatchesExecuted);
        Assert.Equal(2, cappedBatches);
    }

    [Fact]
    public async Task ExpireReservationsJob_WhenBatchFails_ThrowsInvalidOperationExceptionForHangfireRetry()
    {
        ServiceCollection services = new();
        services.AddScoped<IDispatcher>(_ => new StubDispatcher
        {
            OnSend = (_, _) => Task.FromResult<object>(
                Result.Failure<ExpireReservationsResult>(StockErrors.InsufficientReservedStock)),
        });

        await using ServiceProvider provider = services.BuildServiceProvider();
        ExpireReservationsJob job = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new ExpireReservationsOptions { BatchSize = 10, MaxBatchesPerRun = 5 },
            NullLogger<ExpireReservationsJob>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            job.ExecuteAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void ExpireReservationsOptions_Validate_RejectsOutOfRangeValues()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExpireReservationsOptions { BatchSize = 0 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExpireReservationsOptions { BatchSize = 1001 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExpireReservationsOptions { MaxBatchesPerRun = 0 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExpireReservationsOptions { MaxBatchesPerRun = 1001 }.Validate());
        Assert.Throws<ArgumentException>(() => new ExpireReservationsOptions { CronExpression = "  " }.Validate());

        new ExpireReservationsOptions().Validate();
    }

    [Fact]
    public async Task StockLowDomainEventHandler_EnqueuesAlertAndRecordsMetric()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeInventoryOutbox outbox = new();
        long lowStockCounter = 0;

        using MeterListener listener = new();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == InventoryTelemetry.MeterName &&
                instrument.Name == "inventory.stock.low_alerts")
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, measurement, _, _) => Interlocked.Add(ref lowStockCounter, measurement));
        listener.Start();

        StockItemId itemId = StockItemId.New(clock);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        SkuId skuId = SkuId.From(Guid.CreateVersion7(BaseTime));

        StockLowDomainEventHandler handler = new(outbox, NullLogger<StockLowDomainEventHandler>.Instance);
        await handler.HandleAsync(
            new DomainEventNotification<StockLowDomainEvent>(
                new StockLowDomainEvent(itemId, storeId, skuId, available: 2, threshold: 5, clock)),
            TestContext.Current.CancellationToken);

        EnqueuedOutboxRecord record = Assert.Single(outbox.Messages);
        Assert.Equal(InventoryEventTypes.StockLow, record.EventType);
        StockLowIntegrationEvent payload = Assert.IsType<StockLowIntegrationEvent>(record.Payload);
        Assert.Equal(itemId.Value, payload.StockItemId);
        Assert.Equal(storeId, payload.StoreId);
        Assert.Equal(skuId.Value, payload.SkuId);
        Assert.Equal(2, payload.Available);
        Assert.Equal(5, payload.Threshold);
        Assert.True(Interlocked.Read(ref lowStockCounter) >= 1);
    }

    private sealed class StubBatchClaimer(IReadOnlyList<Reservation> reservations) : IExpiredReservationBatchClaimer
    {
        public DateTimeOffset? LastAsOfUtc { get; private set; }

        public int? LastBatchSize { get; private set; }

        public Task<IReadOnlyList<Reservation>> ClaimExpiredBatchAsync(
            DateTimeOffset asOfUtc,
            int batchSize,
            CancellationToken cancellationToken)
        {
            LastAsOfUtc = asOfUtc;
            LastBatchSize = batchSize;
            return Task.FromResult(reservations);
        }
    }

    private sealed class SpyExpiredReservationSqlSession : IExpiredReservationSqlSession
    {
        public bool HasActiveTransaction { get; set; } = true;

        public IReadOnlyList<Guid> LockedIdsToReturn { get; set; } = [];

        public Dictionary<ReservationId, Reservation> ReservationsById { get; } = [];

        public string LastSql { get; private set; } = string.Empty;

        public int LoadCalls { get; private set; }

        public Task<IReadOnlyList<Guid>> LockExpiredReservationIdsAsync(
            string sql,
            DateTimeOffset asOfUtc,
            int batchSize,
            CancellationToken cancellationToken)
        {
            LastSql = sql;
            return Task.FromResult(LockedIdsToReturn);
        }

        public Task<IReadOnlyList<Reservation>> LoadByIdsWithLinesAsync(
            IReadOnlyCollection<ReservationId> reservationIds,
            CancellationToken cancellationToken)
        {
            LoadCalls++;
            IReadOnlyList<Reservation> found = [.. reservationIds
                .Where(ReservationsById.ContainsKey)
                .Select(id => ReservationsById[id])];
            return Task.FromResult(found);
        }
    }
}
