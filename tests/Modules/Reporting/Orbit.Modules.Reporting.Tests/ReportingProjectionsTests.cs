using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Reporting.Consumers;
using Orbit.Modules.Reporting.Projections;

namespace Orbit.Modules.Reporting.Tests;

public sealed class ReportingProjectionsTests
{
    [Fact]
    public void ProjectionSnapshot_EvaluatesSixtySecondFreshnessSla_Deterministically()
    {
        DateTimeOffset projectedAt = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        DailyVendorSalesRow row = new(
            new DateOnly(2026, 12, 6),
            Guid.CreateVersion7(projectedAt),
            "EGP",
            CompletedOrderCount: 3,
            CancelledOrderCount: 1,
            GrossSalesMinorUnits: 45_000,
            CancelledMinorUnits: 5_000,
            CommissionMinorUnits: 4_500,
            EscrowReleasedMinorUnits: 40_500,
            LastProjectedAt: projectedAt);

        ProjectionSnapshot<DailyVendorSalesRow> withinSla = ProjectionSnapshot<DailyVendorSalesRow>.Create(
            [row],
            r => r.LastProjectedAt,
            projectedAt.AddSeconds(60));
        Assert.Equal(projectedAt, withinSla.AsOfUtc);
        Assert.True(withinSla.IsFresh);

        ProjectionSnapshot<DailyVendorSalesRow> stale = ProjectionSnapshot<DailyVendorSalesRow>.Create(
            [row],
            r => r.LastProjectedAt,
            projectedAt.AddSeconds(61));
        Assert.Equal(projectedAt, stale.AsOfUtc);
        Assert.False(stale.IsFresh);

        ProjectionSnapshot<DailyVendorSalesRow> empty = ProjectionSnapshot<DailyVendorSalesRow>.Create(
            [],
            r => r.LastProjectedAt,
            projectedAt);
        Assert.Equal(projectedAt, empty.AsOfUtc);
        Assert.True(empty.IsFresh);
    }

    [Fact]
    public void DerivedMetrics_ComputeNetGmv_ConversionRatios_AndTakeRate_SafelyOnZeroDenominators()
    {
        DateTimeOffset now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

        GmvRow gmv = new(new DateOnly(2026, 12, 6), "EGP", 10, 100_000, 90_000, 15_000, now);
        Assert.Equal(75_000, gmv.NetGmvMinorUnits);

        FunnelRow funnel = new(new DateOnly(2026, 12, 6), 20, 10, 8, 6, 2, now);
        Assert.Equal(0.5m, funnel.CheckoutToOrderRate);
        Assert.Equal(0.8m, funnel.OrderToCaptureRate);
        Assert.Equal(0.3m, funnel.CheckoutToCompletedRate);

        FunnelRow zeroFunnel = new(new DateOnly(2026, 12, 6), 0, 0, 0, 0, 0, now);
        Assert.Equal(0m, zeroFunnel.CheckoutToOrderRate);
        Assert.Equal(0m, zeroFunnel.OrderToCaptureRate);
        Assert.Equal(0m, zeroFunnel.CheckoutToCompletedRate);

        TakeRateRow takeRate = new(new DateOnly(2026, 12, 6), "EGP", 100_000, 20_000, 10_000, 70_000, now);
        Assert.Equal(80_000, takeRate.NetGmvMinorUnits);
        Assert.Equal(0.10m, takeRate.GrossTakeRate);
        Assert.Equal(0.125m, takeRate.NetTakeRate);

        TakeRateRow zeroTakeRate = new(new DateOnly(2026, 12, 6), "EGP", 0, 0, 0, 0, now);
        Assert.Equal(0m, zeroTakeRate.GrossTakeRate);
        Assert.Equal(0m, zeroTakeRate.NetTakeRate);
    }

    [Fact]
    public async Task Consumers_DispatchParameterizedReportingSchemaUpserts_AndStampLastProjectedAt()
    {
        DateTimeOffset occurredAt = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
        DateTimeOffset projectedAt = occurredAt.AddSeconds(4);
        FakeTimeProvider clock = new(projectedAt);
        RecordingConsumerTransactionAccessor tx = new();

        DailyVendorSalesProjection vendorSales = new(tx, new StubConnectionFactory(), clock);
        FunnelProjection funnel = new(tx, new StubConnectionFactory(), clock);
        GmvProjection gmv = new(tx, new StubConnectionFactory(), clock);
        TakeRateProjection takeRate = new(tx, new StubConnectionFactory(), clock);

        Guid vendorId = Guid.CreateVersion7(occurredAt);
        Guid orderGroupId = Guid.CreateVersion7(occurredAt);
        Guid subOrderId = Guid.CreateVersion7(occurredAt);
        Guid buyerId = Guid.CreateVersion7(occurredAt);

        OnOrderCompletedHandler completedHandler = new(vendorSales, funnel);
        await completedHandler.HandleAsync(
            CreateContext(
                OrderingEventTypes.OrderCompleted,
                new OrderCompletedIntegrationEvent(
                    Guid.CreateVersion7(occurredAt),
                    occurredAt,
                    subOrderId,
                    orderGroupId,
                    buyerId,
                    vendorId,
                    25_000,
                    "egp")),
            TestContext.Current.CancellationToken);

        OnPaymentCapturedHandler capturedHandler = new(funnel, gmv, takeRate);
        await capturedHandler.HandleAsync(
            CreateContext(
                PaymentsEventTypes.PaymentCaptured,
                new PaymentCapturedIntegrationEvent(
                    Guid.CreateVersion7(occurredAt),
                    occurredAt,
                    Guid.CreateVersion7(occurredAt),
                    orderGroupId,
                    buyerId,
                    25_000,
                    25_000,
                    "EGP",
                    "paymob",
                    "txn-1")),
            TestContext.Current.CancellationToken);

        Assert.Equal(5, tx.ExecutedCommands.Count);
        Assert.All(tx.ExecutedCommands, cmd =>
        {
            Assert.Contains("reporting.", cmd.Sql, StringComparison.Ordinal);
            Assert.Contains("last_projected_at", cmd.Sql, StringComparison.Ordinal);
            Assert.Contains("ON CONFLICT", cmd.Sql, StringComparison.Ordinal);
            Assert.DoesNotContain("ordering.", cmd.Sql, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("payments.", cmd.Sql, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void AddReportingConsumers_RegistersDapperQueues_AndAllOrderAndPaymentEventTypes()
    {
        ServiceCollection services = new();
        services.AddReportingConsumers();

        ConsumerQueueRegistration[] queues = [.. services
            .Where(d => d.ServiceType == typeof(ConsumerQueueRegistration))
            .Select(d => (ConsumerQueueRegistration)d.ImplementationInstance!)];

        Assert.Equal(2, queues.Length);
        Assert.All(queues, q =>
        {
            Assert.Equal(ConsumerTransactionMode.Dapper, q.TransactionMode);
            Assert.Equal("reporting", q.ConsumerModule);
            Assert.Equal("reporting", q.Schema);
        });

        ConsumerQueueRegistration orderingQueue = Assert.Single(queues, q => q.QueueName == ReportingConsumers.OrderingQueueName);
        Assert.Equal("ordering", orderingQueue.PublisherModule);
        Assert.Contains(OrderingEventTypes.CheckoutStarted, orderingQueue.RoutingKeys);
        Assert.Contains(OrderingEventTypes.OrderGroupPlaced, orderingQueue.RoutingKeys);
        Assert.Contains(OrderingEventTypes.OrderCancelled, orderingQueue.RoutingKeys);
        Assert.Contains(OrderingEventTypes.OrderCompleted, orderingQueue.RoutingKeys);

        ConsumerQueueRegistration paymentsQueue = Assert.Single(queues, q => q.QueueName == ReportingConsumers.PaymentsQueueName);
        Assert.Equal("payments", paymentsQueue.PublisherModule);
        Assert.Contains(PaymentsEventTypes.PaymentCaptured, paymentsQueue.RoutingKeys);
        Assert.Contains(PaymentsEventTypes.RefundIssued, paymentsQueue.RoutingKeys);
        Assert.Contains(PaymentsEventTypes.EscrowReleased, paymentsQueue.RoutingKeys);
        Assert.Contains(PaymentsEventTypes.CommissionCharged, paymentsQueue.RoutingKeys);

        IntegrationEventTypeRegistry registry = new();
        registry.RegisterReportingConsumedEvents();

        Assert.True(registry.TryResolve(OrderingEventTypes.CheckoutStarted, 1, out _));
        Assert.True(registry.TryResolve(OrderingEventTypes.OrderGroupPlaced, 1, out _));
        Assert.True(registry.TryResolve(OrderingEventTypes.OrderCancelled, 1, out _));
        Assert.True(registry.TryResolve(OrderingEventTypes.OrderCompleted, 1, out _));
        Assert.True(registry.TryResolve(PaymentsEventTypes.PaymentCaptured, 1, out _));
        Assert.True(registry.TryResolve(PaymentsEventTypes.RefundIssued, 1, out _));
        Assert.True(registry.TryResolve(PaymentsEventTypes.EscrowReleased, 1, out _));
        Assert.True(registry.TryResolve(PaymentsEventTypes.CommissionCharged, 1, out _));
    }

    private static ConsumeContext<TEvent> CreateContext<TEvent>(string eventType, TEvent message)
        where TEvent : class
        => new(
            Message: message,
            EventId: Guid.CreateVersion7(),
            EventType: eventType,
            Version: 1,
            OccurredAt: new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero),
            AggregateId: Guid.CreateVersion7().ToString("D"),
            AggregateVersion: 1,
            CorrelationId: null,
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);

    private sealed class RecordingConsumerTransactionAccessor : IConsumerTransactionAccessor
    {
        public List<(string Sql, object? Param)> ExecutedCommands { get; } = [];

        public bool HasActiveTransaction => true;

        public string Schema => "reporting";

        public Task<int> ExecuteAsync(
            string sql,
            object? param = null,
            int? commandTimeout = null,
            CancellationToken cancellationToken = default)
        {
            ExecutedCommands.Add((sql, param));
            return Task.FromResult(1);
        }

        public Task<IEnumerable<T>> QueryAsync<T>(string sql, object? param = null, int? commandTimeout = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<T> QuerySingleAsync<T>(string sql, object? param = null, int? commandTimeout = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<T?> QuerySingleOrDefaultAsync<T>(string sql, object? param = null, int? commandTimeout = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, int? commandTimeout = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class StubConnectionFactory : Orbit.BuildingBlocks.Infrastructure.Persistence.IDbConnectionFactory
    {
        public ValueTask<System.Data.Common.DbConnection> OpenReadConnectionAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public ValueTask<System.Data.Common.DbConnection> OpenWriteConnectionAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
