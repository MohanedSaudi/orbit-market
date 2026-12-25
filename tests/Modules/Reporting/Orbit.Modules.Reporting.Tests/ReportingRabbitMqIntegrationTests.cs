using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Reporting.Consumers;
using Orbit.Modules.Reporting.Persistence;
using Orbit.Modules.Reporting.Projections;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;

using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace Orbit.Modules.Reporting.Tests;

[Trait("Category", "Integration")]
public sealed class ReportingRabbitMqIntegrationTests
{
    [Fact]
    public async Task OrderAndPaymentEvents_UpdateAllFourProjections_IdempotentlyViaInbox_WithLastProjectedAt()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        await using PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:18-alpine").Build();
        await using RabbitMqContainer rabbitMq = new RabbitMqBuilder("rabbitmq:4.0-management-alpine").Build();
        await Task.WhenAll(postgres.StartAsync(ct), rabbitMq.StartAsync(ct));

        string pgConnectionString = postgres.GetConnectionString();
        string rmqConnectionString = rabbitMq.GetConnectionString();

        DateTimeOffset occurredAt = new(2026, 12, 6, 14, 0, 0, TimeSpan.Zero);
        DateTimeOffset projectedAt = occurredAt.AddSeconds(5);
        FakeTimeProvider clock = new(projectedAt);

        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(clock);
        services.AddReportingModule(pgConnectionString);
        services.AddOrbitRabbitMqPublisher(new RabbitMqOptions { ConnectionString = rmqConnectionString });
        services.AddOrbitRabbitMqConsumer(
            new RabbitMqConsumerOptions(),
            registry => registry.RegisterReportingConsumedEvents());
        services.AddReportingConsumers();

        await using ServiceProvider sp = services.BuildServiceProvider();

        await using (AsyncServiceScope migrateScope = sp.CreateAsyncScope())
        {
            ReportingDbContext db = migrateScope.ServiceProvider.GetRequiredService<ReportingDbContext>();
            await db.Database.MigrateAsync(ct);
        }

        RabbitMqTopologyInitializer topology = sp.GetRequiredService<RabbitMqTopologyInitializer>();
        await topology.InitializeAsync(
            publisherModules: ["ordering", "payments", "pricing", "reviews", "ads"],
            consumerQueues:
            [
                new ConsumerQueueTopology(
                    "ordering",
                    ReportingConsumers.OrderingQueueName,
                    [
                        OrderingEventTypes.CheckoutStarted,
                        OrderingEventTypes.OrderGroupPlaced,
                        OrderingEventTypes.OrderCancelled,
                        OrderingEventTypes.OrderCompleted,
                    ]),
                new ConsumerQueueTopology(
                    "payments",
                    ReportingConsumers.PaymentsQueueName,
                    [
                        PaymentsEventTypes.PaymentCaptured,
                        PaymentsEventTypes.RefundIssued,
                        PaymentsEventTypes.EscrowReleased,
                        PaymentsEventTypes.CommissionCharged,
                    ]),
                new ConsumerQueueTopology(
                    "pricing",
                    ReportingConsumers.PricingQueueName,
                    [
                        PricingEventTypes.CouponRedeemed,
                    ]),
                new ConsumerQueueTopology(
                    "reviews",
                    ReportingConsumers.ReviewsQueueName,
                    [
                        ReviewEventTypes.ReviewPublished,
                    ]),
                new ConsumerQueueTopology(
                    "ads",
                    ReportingConsumers.AdsQueueName,
                    [
                        AdsEventTypes.AdClickCharged,
                        AdsEventTypes.InvalidClickDiscarded,
                        AdsEventTypes.CampaignActivated,
                        AdsEventTypes.CampaignPaused,
                        AdsEventTypes.CampaignBudgetExhausted,
                        AdsEventTypes.PlacementExpired,
                    ]),
            ],
            ct);

        RabbitMqConsumerHost consumerHost = sp.GetServices<IHostedService>().OfType<RabbitMqConsumerHost>().Single();
        await consumerHost.StartAsync(ct);

        try
        {
            IPublishEndpoint publisher = sp.GetRequiredService<IPublishEndpoint>();

            Guid vendorId = Guid.CreateVersion7(occurredAt);
            Guid buyerId = Guid.CreateVersion7(occurredAt);
            Guid orderGroupId = Guid.CreateVersion7(occurredAt);
            Guid subOrderCompletedId = Guid.CreateVersion7(occurredAt);
            Guid subOrderCancelledId = Guid.CreateVersion7(occurredAt);
            Guid paymentIntentId = Guid.CreateVersion7(occurredAt);

            CheckoutStartedIntegrationEvent checkoutStarted = new(
                Guid.CreateVersion7(occurredAt), occurredAt, orderGroupId, buyerId, Guid.CreateVersion7(occurredAt), occurredAt.AddMinutes(10));
            OrderGroupPlacedIntegrationEvent groupPlaced = new(
                Guid.CreateVersion7(occurredAt), occurredAt, orderGroupId, buyerId, paymentIntentId, null, 100_000, "EGP", [], [subOrderCompletedId, subOrderCancelledId]);
            OrderCompletedIntegrationEvent orderCompleted = new(
                Guid.CreateVersion7(occurredAt), occurredAt, subOrderCompletedId, orderGroupId, buyerId, vendorId, 80_000, "EGP");
            OrderCancelledIntegrationEvent orderCancelled = new(
                Guid.CreateVersion7(occurredAt), occurredAt, subOrderCancelledId, orderGroupId, buyerId, vendorId, 20_000, "EGP", "buyer_request");

            PaymentCapturedIntegrationEvent paymentCaptured = new(
                Guid.CreateVersion7(occurredAt), occurredAt, paymentIntentId, orderGroupId, buyerId, 100_000, 100_000, "EGP", "paymob", "cap-1");
            RefundIssuedIntegrationEvent refundIssued = new(
                Guid.CreateVersion7(occurredAt), occurredAt, paymentIntentId, orderGroupId, buyerId, 20_000, 20_000, "EGP", "partial_cancel", "paymob", "ref-1");
            CommissionChargedIntegrationEvent commissionCharged = new(
                Guid.CreateVersion7(occurredAt), occurredAt, Guid.CreateVersion7(occurredAt), subOrderCompletedId, vendorId, 8_000, "EGP");
            EscrowReleasedIntegrationEvent escrowReleased = new(
                Guid.CreateVersion7(occurredAt), occurredAt, Guid.CreateVersion7(occurredAt), subOrderCompletedId, vendorId, 72_000, "EGP");

            // Publish every event ONCE, then intentionally publish DUPLICATE deliveries for both Order and Payment events.
            await PublishAsync(publisher, "ordering", OrderingEventTypes.CheckoutStarted, checkoutStarted.EventId, orderGroupId, occurredAt, checkoutStarted, ct);
            await PublishAsync(publisher, "ordering", OrderingEventTypes.OrderGroupPlaced, groupPlaced.EventId, orderGroupId, occurredAt, groupPlaced, ct);
            await PublishAsync(publisher, "ordering", OrderingEventTypes.OrderCompleted, orderCompleted.EventId, subOrderCompletedId, occurredAt, orderCompleted, ct);
            await PublishAsync(publisher, "ordering", OrderingEventTypes.OrderCancelled, orderCancelled.EventId, subOrderCancelledId, occurredAt, orderCancelled, ct);
            await PublishAsync(publisher, "payments", PaymentsEventTypes.PaymentCaptured, paymentCaptured.EventId, paymentIntentId, occurredAt, paymentCaptured, ct);
            await PublishAsync(publisher, "payments", PaymentsEventTypes.RefundIssued, refundIssued.EventId, paymentIntentId, occurredAt, refundIssued, ct);
            await PublishAsync(publisher, "payments", PaymentsEventTypes.CommissionCharged, commissionCharged.EventId, subOrderCompletedId, occurredAt, commissionCharged, ct);
            await PublishAsync(publisher, "payments", PaymentsEventTypes.EscrowReleased, escrowReleased.EventId, subOrderCompletedId, occurredAt, escrowReleased, ct);

            // Duplicate deliveries (must be deduplicated by reporting.inbox_messages)
            await PublishAsync(publisher, "ordering", OrderingEventTypes.OrderCompleted, orderCompleted.EventId, subOrderCompletedId, occurredAt, orderCompleted, ct);
            await PublishAsync(publisher, "payments", PaymentsEventTypes.PaymentCaptured, paymentCaptured.EventId, paymentIntentId, occurredAt, paymentCaptured, ct);
            await PublishAsync(publisher, "payments", PaymentsEventTypes.CommissionCharged, commissionCharged.EventId, subOrderCompletedId, occurredAt, commissionCharged, ct);

            await WaitForInboxCountAsync(pgConnectionString, expectedCount: 8, ct);
            // Allow duplicates to settle as well
            await Task.Delay(TimeSpan.FromMilliseconds(400), ct);

            DateOnly metricDate = DateOnly.FromDateTime(occurredAt.UtcDateTime);

            await using AsyncServiceScope queryScope = sp.CreateAsyncScope();
            DailyVendorSalesProjection vendorSalesProjection = queryScope.ServiceProvider.GetRequiredService<DailyVendorSalesProjection>();
            FunnelProjection funnelProjection = queryScope.ServiceProvider.GetRequiredService<FunnelProjection>();
            GmvProjection gmvProjection = queryScope.ServiceProvider.GetRequiredService<GmvProjection>();
            TakeRateProjection takeRateProjection = queryScope.ServiceProvider.GetRequiredService<TakeRateProjection>();

            ProjectionSnapshot<DailyVendorSalesRow> vendorSales = await vendorSalesProjection.GetByVendorAsync(vendorId, metricDate, metricDate, ct);
            DailyVendorSalesRow vsRow = Assert.Single(vendorSales.Rows);
            Assert.Equal(1, vsRow.CompletedOrderCount);
            Assert.Equal(1, vsRow.CancelledOrderCount);
            Assert.Equal(80_000, vsRow.GrossSalesMinorUnits);
            Assert.Equal(20_000, vsRow.CancelledMinorUnits);
            Assert.Equal(8_000, vsRow.CommissionMinorUnits);
            Assert.Equal(72_000, vsRow.EscrowReleasedMinorUnits);
            Assert.Equal(projectedAt, vsRow.LastProjectedAt);
            Assert.True(vendorSales.IsFresh);

            ProjectionSnapshot<FunnelRow> funnel = await funnelProjection.GetRangeAsync(metricDate, metricDate, ct);
            FunnelRow fRow = Assert.Single(funnel.Rows);
            Assert.Equal(1, fRow.CheckoutsStarted);
            Assert.Equal(1, fRow.OrderGroupsPlaced);
            Assert.Equal(1, fRow.PaymentsCaptured);
            Assert.Equal(1, fRow.OrdersCompleted);
            Assert.Equal(1, fRow.OrdersCancelled);
            Assert.Equal(projectedAt, fRow.LastProjectedAt);
            Assert.True(funnel.IsFresh);

            ProjectionSnapshot<GmvRow> gmv = await gmvProjection.GetRangeAsync(metricDate, metricDate, "EGP", ct);
            GmvRow gRow = Assert.Single(gmv.Rows);
            Assert.Equal(1, gRow.OrderGroupCount);
            Assert.Equal(100_000, gRow.PlacedGmvMinorUnits);
            Assert.Equal(100_000, gRow.CapturedGmvMinorUnits);
            Assert.Equal(20_000, gRow.RefundedMinorUnits);
            Assert.Equal(80_000, gRow.NetGmvMinorUnits);
            Assert.Equal(projectedAt, gRow.LastProjectedAt);
            Assert.True(gmv.IsFresh);

            ProjectionSnapshot<TakeRateRow> takeRate = await takeRateProjection.GetRangeAsync(metricDate, metricDate, "EGP", ct);
            TakeRateRow trRow = Assert.Single(takeRate.Rows);
            Assert.Equal(100_000, trRow.CapturedGmvMinorUnits);
            Assert.Equal(20_000, trRow.RefundedMinorUnits);
            Assert.Equal(8_000, trRow.CommissionMinorUnits);
            Assert.Equal(72_000, trRow.EscrowReleasedMinorUnits);
            Assert.Equal(0.08m, trRow.GrossTakeRate);
            Assert.Equal(0.10m, trRow.NetTakeRate);
            Assert.Equal(projectedAt, trRow.LastProjectedAt);
            Assert.True(takeRate.IsFresh);
        }
        finally
        {
            await consumerHost.StopAsync(CancellationToken.None);
        }
    }

    private static Task PublishAsync<TEvent>(
        IPublishEndpoint publisher,
        string module,
        string eventType,
        Guid eventId,
        Guid aggregateId,
        DateTimeOffset occurredAt,
        TEvent payload,
        CancellationToken ct)
        where TEvent : class
        => publisher.PublishAsync(
            payload,
            new PublishContext(
                Module: module,
                AggregateId: aggregateId.ToString("D"),
                AggregateVersion: 1,
                EventType: eventType,
                Version: 1,
                RoutingKey: eventType,
                EventId: eventId,
                OccurredAt: occurredAt),
            ct);

    private static async Task WaitForInboxCountAsync(string connectionString, int expectedCount, CancellationToken ct)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(20);
        await using NpgsqlConnection conn = new(connectionString);
        await conn.OpenAsync(ct);

        while (DateTime.UtcNow < deadline)
        {
            long count = await conn.ExecuteScalarAsync<long>(
                new CommandDefinition("SELECT COUNT(*) FROM reporting.inbox_messages;", cancellationToken: ct));
            if (count >= expectedCount)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), ct);
        }

        long finalCount = await conn.ExecuteScalarAsync<long>(
            new CommandDefinition("SELECT COUNT(*) FROM reporting.inbox_messages;", cancellationToken: ct));
        Assert.True(finalCount >= expectedCount, $"Expected at least {expectedCount} inbox rows in reporting.inbox_messages, found {finalCount}.");
    }
}
