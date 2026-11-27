using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Tests.Messaging.Publisher;

using RabbitMQ.Client;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Messaging.Consumer;

[Collection(MessagingPublisherTestSuite.Name)]
[Trait("Category", "Integration")]
public sealed class ConsumerTransactionOwnershipTests(PostgresFixture postgres, RabbitMqFixture rabbitMq)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EfCoreHandler_CommitAndRollback_KeepInboxBusinessAndCascadingOutboxAtomic(bool shouldFail)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"tx_ef_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);
        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var provider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(provider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildEfConsumerServices(
            postgres.AdminConnectionString,
            schema,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                new EfOutboxHandler(sp.GetRequiredService<ConsumerTestDbContext>(), TimeProvider.System, shouldFail)));

        var reg = ConsumerQueueRegistration.ForEfCore<ConsumerTestDbContext>(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            provider, rabbitOptions, new RabbitMqConsumerOptions { RetryStages = ConsumerTestHelper.FastRetryStages },
            [reg], registry, services.GetRequiredService<IServiceScopeFactory>(),
            new SystemTextJsonEnvelopeSerializer(), TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        await using var publisher = ConsumerTestHelper.CreatePublisher(provider, rabbitOptions);
        IntegrationEventEnvelope envelope = IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(), eventType, 1, TimeProvider.System.GetUtcNow(), "corr-ef", null, null,
            Guid.CreateVersion7().ToString("D"), 1, $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":100.00}""");
        await publisher.PublishEnvelopeAsync(envelope, producerModule, eventType, ct);

        if (shouldFail)
        {
            BasicGetResult? dlq = await ConsumerTestHelper.WaitForQueueMessageAsync(provider, $"{queueName}.dlq", TimeSpan.FromSeconds(10), ct);
            Assert.NotNull(dlq);
            await host.StopAsync(ct);

            Assert.Equal(0, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct));
            Assert.Equal(0, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "consumed_orders", ct));
            Assert.Equal(0, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "outbox_messages", ct));
        }
        else
        {
            bool ok = await ConsumerTestHelper.WaitUntilAsync(
                async () => await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "outbox_messages", ct) == 1,
                TimeSpan.FromSeconds(10),
                ct);
            Assert.True(ok);
            await host.StopAsync(ct);

            Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct));
            Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "consumed_orders", ct));
            Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "outbox_messages", ct));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DapperHandler_CommitAndRollback_KeepInboxAndDapperWritesAtomic(bool shouldFail)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"tx_dap_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"rpt_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);
        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var provider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(provider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildDapperConsumerServices(
            postgres.AdminConnectionString,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                new DapperWriteHandler(sp.GetRequiredService<IConsumerTransactionAccessor>(), shouldFail)));

        var reg = ConsumerQueueRegistration.ForDapper(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            provider, rabbitOptions, new RabbitMqConsumerOptions { RetryStages = ConsumerTestHelper.FastRetryStages },
            [reg], registry, services.GetRequiredService<IServiceScopeFactory>(),
            new SystemTextJsonEnvelopeSerializer(), TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        await using var publisher = ConsumerTestHelper.CreatePublisher(provider, rabbitOptions);
        IntegrationEventEnvelope envelope = IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(), eventType, 1, TimeProvider.System.GetUtcNow(), null, null, null,
            Guid.CreateVersion7().ToString("D"), 1, $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":45.00}""");
        await publisher.PublishEnvelopeAsync(envelope, producerModule, eventType, ct);

        if (shouldFail)
        {
            BasicGetResult? dlq = await ConsumerTestHelper.WaitForQueueMessageAsync(provider, $"{queueName}.dlq", TimeSpan.FromSeconds(10), ct);
            Assert.NotNull(dlq);
            await host.StopAsync(ct);

            Assert.Equal(0, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct));
            Assert.Equal(0, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "dapper_audit_entries", ct));
        }
        else
        {
            bool ok = await ConsumerTestHelper.WaitUntilAsync(
                async () => await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "dapper_audit_entries", ct) == 1,
                TimeSpan.FromSeconds(10),
                ct);
            Assert.True(ok);
            await host.StopAsync(ct);

            Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct));
            Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "dapper_audit_entries", ct));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MixedEfCoreAndDapperWrites_ShareSameTransaction_AndCommitOrRollbackAtomically(bool shouldFail)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"tx_mix_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);
        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var provider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(provider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        IConsumerTransactionAccessor? leakedAccessor = null;
        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildEfConsumerServices(
            postgres.AdminConnectionString,
            schema,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                new MixedEfAndDapperHandler(
                    sp.GetRequiredService<ConsumerTestDbContext>(),
                    sp.GetRequiredService<IConsumerTransactionAccessor>(),
                    TimeProvider.System,
                    shouldFail,
                    acc => leakedAccessor = acc)));

        var reg = ConsumerQueueRegistration.ForEfCore<ConsumerTestDbContext>(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            provider, rabbitOptions, new RabbitMqConsumerOptions { RetryStages = ConsumerTestHelper.FastRetryStages },
            [reg], registry, services.GetRequiredService<IServiceScopeFactory>(),
            new SystemTextJsonEnvelopeSerializer(), TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        await using var publisher = ConsumerTestHelper.CreatePublisher(provider, rabbitOptions);
        IntegrationEventEnvelope envelope = IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(), eventType, 1, TimeProvider.System.GetUtcNow(), null, null, null,
            Guid.CreateVersion7().ToString("D"), 1, $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":188.00}""");
        await publisher.PublishEnvelopeAsync(envelope, producerModule, eventType, ct);

        if (shouldFail)
        {
            BasicGetResult? dlq = await ConsumerTestHelper.WaitForQueueMessageAsync(provider, $"{queueName}.dlq", TimeSpan.FromSeconds(10), ct);
            Assert.NotNull(dlq);
            await host.StopAsync(ct);

            Assert.Equal(0, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct));
            Assert.Equal(0, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "consumed_orders", ct));
            Assert.Equal(0, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "dapper_audit_entries", ct));
        }
        else
        {
            bool ok = await ConsumerTestHelper.WaitUntilAsync(
                async () => await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "consumed_orders", ct) == 1,
                TimeSpan.FromSeconds(10),
                ct);
            Assert.True(ok);
            await host.StopAsync(ct);

            Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct));
            Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "consumed_orders", ct));
            Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "dapper_audit_entries", ct));
        }

        // Verify transaction accessor cannot execute commands or expose previous delivery's transaction after completion!
        Assert.NotNull(leakedAccessor);
        Assert.False(leakedAccessor.HasActiveTransaction);
        Assert.Throws<InvalidOperationException>(() => leakedAccessor.Schema);
        await Assert.ThrowsAsync<InvalidOperationException>(() => leakedAccessor.ExecuteAsync("SELECT 1;", cancellationToken: ct));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MultipleHandlersInOneModelAPipeline_AllCommitOrAllRollBackTogether(bool secondHandlerFails)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"tx_multi_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);
        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var provider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(provider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildEfConsumerServices(
            postgres.AdminConnectionString,
            schema,
            sc =>
            {
                sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                    new EfOutboxHandler(sp.GetRequiredService<ConsumerTestDbContext>(), TimeProvider.System, shouldFail: false));
                sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                    new DapperWriteHandler(sp.GetRequiredService<IConsumerTransactionAccessor>(), shouldFail: secondHandlerFails));
            });

        var reg = ConsumerQueueRegistration.ForEfCore<ConsumerTestDbContext>(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            provider, rabbitOptions, new RabbitMqConsumerOptions { RetryStages = ConsumerTestHelper.FastRetryStages },
            [reg], registry, services.GetRequiredService<IServiceScopeFactory>(),
            new SystemTextJsonEnvelopeSerializer(), TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        await using var publisher = ConsumerTestHelper.CreatePublisher(provider, rabbitOptions);
        IntegrationEventEnvelope envelope = IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(), eventType, 1, TimeProvider.System.GetUtcNow(), null, null, null,
            Guid.CreateVersion7().ToString("D"), 1, $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":66.00}""");
        await publisher.PublishEnvelopeAsync(envelope, producerModule, eventType, ct);

        if (secondHandlerFails)
        {
            BasicGetResult? dlq = await ConsumerTestHelper.WaitForQueueMessageAsync(provider, $"{queueName}.dlq", TimeSpan.FromSeconds(10), ct);
            Assert.NotNull(dlq);
            await host.StopAsync(ct);

            Assert.Equal(0, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct));
            Assert.Equal(0, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "consumed_orders", ct));
            Assert.Equal(0, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "dapper_audit_entries", ct));
        }
        else
        {
            bool ok = await ConsumerTestHelper.WaitUntilAsync(
                async () => await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "dapper_audit_entries", ct) == 1,
                TimeSpan.FromSeconds(10),
                ct);
            Assert.True(ok);
            await host.StopAsync(ct);

            Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct));
            Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "consumed_orders", ct));
            Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "dapper_audit_entries", ct));
        }
    }

    [Fact]
    public async Task BoundedConcurrencyAndGracefulShutdown_EnforcesMaxConcurrencyAndRollsBackAbortedInFlightTransaction()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"tx_conc_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);
        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var provider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(provider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        int active = 0;
        int peakConcurrency = 0;
        var twoActiveTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstWave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int waveCount = 0;

        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildDapperConsumerServices(
            postgres.AdminConnectionString,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                new ConcurrencyTrackingHandler(
                    sp.GetRequiredService<IConsumerTransactionAccessor>(),
                    () =>
                    {
                        int cur = Interlocked.Increment(ref active);
                        int prev;
                        do
                        {
                            prev = Volatile.Read(ref peakConcurrency);
                        }
                        while (cur > prev && Interlocked.CompareExchange(ref peakConcurrency, cur, prev) != prev);

                        if (cur == 2)
                        {
                            twoActiveTcs.TrySetResult();
                        }
                    },
                    () => Interlocked.Decrement(ref active),
                    () => Interlocked.Increment(ref waveCount) <= 2 ? releaseFirstWave.Task : Task.Delay(TimeSpan.FromSeconds(30)))));

        var consumerOptions = new RabbitMqConsumerOptions
        {
            PrefetchCount = 6,
            MaxConcurrency = 2,
            GracefulDrainTimeout = TimeSpan.FromMilliseconds(350),
            RetryStages = ConsumerTestHelper.FastRetryStages
        };

        var reg = ConsumerQueueRegistration.ForDapper(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            provider, rabbitOptions, consumerOptions, [reg], registry,
            services.GetRequiredService<IServiceScopeFactory>(), new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        await using var publisher = ConsumerTestHelper.CreatePublisher(provider, rabbitOptions);
        for (int i = 0; i < 4; i++)
        {
            IntegrationEventEnvelope env = IntegrationEventEnvelope.Create(
                Guid.CreateVersion7(), eventType, 1, TimeProvider.System.GetUtcNow(), null, null, null,
                Guid.CreateVersion7().ToString("D"), 1, $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":{{i + 1}}}""");
            await publisher.PublishEnvelopeAsync(env, producerModule, eventType, ct);
        }

        // Wait until exactly 2 are running in parallel, verify peak never exceeds MaxConcurrency (2).
        await twoActiveTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        await Task.Delay(150, ct);
        Assert.Equal(2, Volatile.Read(ref peakConcurrency));

        // Let first 2 finish cleanly, then remaining 2 enter long wait -> trigger shutdown!
        releaseFirstWave.TrySetResult();
        bool twoCommitted = await ConsumerTestHelper.WaitUntilAsync(
            async () => await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "dapper_audit_entries", ct) == 2,
            TimeSpan.FromSeconds(10),
            ct);
        Assert.True(twoCommitted);

        // Wait briefly for wave 2 to start and write uncommitted SQL, then stop host gracefully (triggers drain timeout rollback).
        bool wave2Started = await ConsumerTestHelper.WaitUntilAsync(
            () => Task.FromResult(Volatile.Read(ref waveCount) >= 3),
            TimeSpan.FromSeconds(5),
            ct);
        Assert.True(wave2Started);

        await host.StopAsync(ct);

        // Wave 2 transactions must have rolled back cleanly (only wave 1's 2 rows committed; ZERO DLQ messages!).
        Assert.Equal(2, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct));
        Assert.Equal(2, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "dapper_audit_entries", ct));

        await using IChannel inspect = await provider.CreateChannelAsync(ct);
        Assert.Null(await inspect.BasicGetAsync($"{queueName}.dlq", autoAck: true, cancellationToken: ct));
    }

    [Fact]
    public async Task EfCoreRetryingExecutionStrategy_IsRejectedFailFast()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"tx_retry_strat_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);
        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var provider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(provider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildEfConsumerServices(
            postgres.AdminConnectionString,
            schema,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                new EfOutboxHandler(sp.GetRequiredService<ConsumerTestDbContext>(), TimeProvider.System, shouldFail: false)),
            enableRetryOnFailure: true);

        var reg = ConsumerQueueRegistration.ForEfCore<ConsumerTestDbContext>(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            provider, rabbitOptions, new RabbitMqConsumerOptions { RetryStages = ConsumerTestHelper.FastRetryStages },
            [reg], registry, services.GetRequiredService<IServiceScopeFactory>(),
            new SystemTextJsonEnvelopeSerializer(), TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync(ct));
    }

    private sealed class EfOutboxHandler(ConsumerTestDbContext db, TimeProvider timeProvider, bool shouldFail)
        : IIntegrationEventHandler<TestOrderGroupPlacedEvent>
    {
        public Task HandleAsync(ConsumeContext<TestOrderGroupPlacedEvent> context, CancellationToken cancellationToken)
        {
            db.ConsumedOrders.Add(ConsumedOrderAggregate.Create(
                context.Message.OrderGroupId, context.Message.TotalAmount, "ef-write", raiseCascadingEvent: true, timeProvider));

            if (shouldFail)
            {
                throw new NonRetryableIntegrationEventException("test_rollback", "Forcing atomic rollback.");
            }

            return Task.CompletedTask;
        }
    }

    private sealed class DapperWriteHandler(IConsumerTransactionAccessor txAccessor, bool shouldFail)
        : IIntegrationEventHandler<TestOrderGroupPlacedEvent>
    {
        public async Task HandleAsync(ConsumeContext<TestOrderGroupPlacedEvent> context, CancellationToken cancellationToken)
        {
            await txAccessor.ExecuteAsync(
                $"""INSERT INTO "{txAccessor.Schema}".dapper_audit_entries (id, event_id, note) VALUES (@Id, @EventId, 'dapper');""",
                new { Id = Guid.CreateVersion7(), context.EventId },
                cancellationToken: cancellationToken);

            if (shouldFail)
            {
                throw new NonRetryableIntegrationEventException("test_dapper_rollback", "Forcing Dapper rollback.");
            }
        }
    }

    private sealed class MixedEfAndDapperHandler(
        ConsumerTestDbContext db,
        IConsumerTransactionAccessor txAccessor,
        TimeProvider timeProvider,
        bool shouldFail,
        Action<IConsumerTransactionAccessor> captureAccessor)
        : IIntegrationEventHandler<TestOrderGroupPlacedEvent>
    {
        public async Task HandleAsync(ConsumeContext<TestOrderGroupPlacedEvent> context, CancellationToken cancellationToken)
        {
            captureAccessor(txAccessor);
            Assert.True(txAccessor.HasActiveTransaction);

            db.ConsumedOrders.Add(ConsumedOrderAggregate.Create(
                context.Message.OrderGroupId, context.Message.TotalAmount, "mixed-ef", raiseCascadingEvent: false, timeProvider));

            await txAccessor.ExecuteAsync(
                $"""INSERT INTO "{txAccessor.Schema}".dapper_audit_entries (id, event_id, note) VALUES (@Id, @EventId, 'mixed-dapper');""",
                new { Id = Guid.CreateVersion7(), context.EventId },
                cancellationToken: cancellationToken);

            if (shouldFail)
            {
                throw new NonRetryableIntegrationEventException("test_mixed_rollback", "Forcing mixed rollback.");
            }
        }
    }

    private sealed class ConcurrencyTrackingHandler(
        IConsumerTransactionAccessor txAccessor,
        Action onEnter,
        Action onExit,
        Func<Task> getWaitTask)
        : IIntegrationEventHandler<TestOrderGroupPlacedEvent>
    {
        public async Task HandleAsync(ConsumeContext<TestOrderGroupPlacedEvent> context, CancellationToken cancellationToken)
        {
            onEnter();
            try
            {
                await txAccessor.ExecuteAsync(
                    $"""INSERT INTO "{txAccessor.Schema}".dapper_audit_entries (id, event_id, note) VALUES (@Id, @EventId, 'conc');""",
                    new { Id = Guid.CreateVersion7(), context.EventId },
                    cancellationToken: cancellationToken);

                await getWaitTask().WaitAsync(cancellationToken);
            }
            finally
            {
                onExit();
            }
        }
    }
}
