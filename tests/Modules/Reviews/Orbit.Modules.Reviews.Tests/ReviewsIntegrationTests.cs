using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.Modules.Catalog.Contracts;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Reviews.Consumers;
using Orbit.Modules.Reviews.Contracts;
using Orbit.Modules.Reviews.Contracts.Dtos;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;
using Orbit.Modules.Reviews.CreateReview;
using Orbit.Modules.Reviews.DeleteMyReview;
using Orbit.Modules.Reviews.GetRatingSummary;
using Orbit.Modules.Reviews.ListProductReviews;
using Orbit.Modules.Reviews.ModerateReview;
using Orbit.Modules.Reviews.Persistence;

using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace Orbit.Modules.Reviews.Tests;

[Trait("Category", "Integration")]
public sealed class ReviewsIntegrationTests
{
    [Fact]
    public async Task EndToEnd_ShipmentDeliveredInboxDedup_CreateConflict409_Moderation_DapperReads_AndUserAnonymized()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        await using PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:18-alpine").Build();
        await using RabbitMqContainer rabbitMq = new RabbitMqBuilder("rabbitmq:4.0-management-alpine").Build();
        await Task.WhenAll(postgres.StartAsync(ct), rabbitMq.StartAsync(ct));

        string pgConnectionString = postgres.GetConnectionString();
        string rmqConnectionString = rabbitMq.GetConnectionString();

        DateTimeOffset now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider clock = new(now);

        Guid subOrderId = Guid.CreateVersion7(now);
        Guid buyerId = Guid.CreateVersion7(now);
        Guid moderatorId = Guid.CreateVersion7(now);
        Guid storeId = Guid.CreateVersion7(now);
        Guid skuId = Guid.CreateVersion7(now);
        Guid productId = Guid.CreateVersion7(now);
        Guid orderLineId = Guid.CreateVersion7(now);

        StubOrderingApi orderingApi = new(new SubOrderSummaryDto(
            subOrderId,
            Guid.CreateVersion7(now),
            buyerId,
            storeId,
            "Delivered",
            1000,
            50,
            1050,
            "EGP",
            new OrderAddressDto("Buyer", "+201000000000", "1 St", null, "Cairo", "C", null, "EG"),
            now.AddDays(-2),
            now.AddDays(12),
            [
                new OrderLineDto(orderLineId, skuId, "SKU-1", 1, false, new OrderLinePriceSnapshotDto(1000, 1000, 0, 1000, 0.14m, 140, 0.1m, "EGP", now)),
            ]));
        StubCatalogApi catalogApi = new(
            new VariantSummaryDto(skuId, productId, storeId, "SKU-1", new LocalizedTextDto("Phone", "هاتف"), new Dictionary<string, string>(), true));

        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<IOrderingApi>(orderingApi);
        services.AddSingleton<ICatalogApi>(catalogApi);
        services.AddReviewsModule(pgConnectionString);
        services.AddOrbitRabbitMqPublisher(new RabbitMqOptions { ConnectionString = rmqConnectionString });
        services.AddOrbitRabbitMqConsumer(
            new RabbitMqConsumerOptions(),
            registry => registry.RegisterReviewsConsumedEvents());
        services.AddReviewsConsumers();

        await using ServiceProvider sp = services.BuildServiceProvider();

        await using (AsyncServiceScope migrateScope = sp.CreateAsyncScope())
        {
            ReviewsDbContext db = migrateScope.ServiceProvider.GetRequiredService<ReviewsDbContext>();
            await db.Database.MigrateAsync(ct);
        }

        RabbitMqTopologyInitializer topology = sp.GetRequiredService<RabbitMqTopologyInitializer>();
        await topology.InitializeAsync(
            publisherModules: ["fulfillment", "identity"],
            consumerQueues:
            [
                new ConsumerQueueTopology("fulfillment", ReviewsConsumers.FulfillmentQueueName, [FulfillmentEventTypes.ShipmentDelivered]),
                new ConsumerQueueTopology("identity", ReviewsConsumers.IdentityQueueName, [ReviewsConsumers.UserAnonymizedEventType]),
            ],
            ct);

        RabbitMqConsumerHost consumerHost = sp.GetServices<IHostedService>().OfType<RabbitMqConsumerHost>().Single();
        await consumerHost.StartAsync(ct);
        await consumerHost.WaitUntilReadyAsync(ct);

        try
        {
            IPublishEndpoint publisher = sp.GetRequiredService<IPublishEndpoint>();
            Guid deliveredEventId = Guid.CreateVersion7(now);
            ShipmentDeliveredIntegrationEvent deliveredEvent = new(
                deliveredEventId,
                now,
                Guid.CreateVersion7(now),
                subOrderId,
                "ARAMEX",
                "TRK-42",
                now);

            PublishContext deliveredContext = new(
                Module: "fulfillment",
                AggregateId: subOrderId.ToString("D"),
                AggregateVersion: 1,
                EventType: FulfillmentEventTypes.ShipmentDelivered,
                Version: 1,
                RoutingKey: FulfillmentEventTypes.ShipmentDelivered,
                EventId: deliveredEventId,
                OccurredAt: now);

            // Publish duplicate ShipmentDelivered events with same EventId to verify inbox dedup
            await publisher.PublishAsync(deliveredEvent, deliveredContext, ct);
            await publisher.PublishAsync(deliveredEvent, deliveredContext, ct);

            await WaitUntilAsync(async () =>
            {
                await using NpgsqlConnection conn = new(pgConnectionString);
                int count = await conn.ExecuteScalarAsync<int>(
                    "SELECT COUNT(*) FROM reviews.delivered_order_lines WHERE order_line_id = @OrderLineId;",
                    new { OrderLineId = orderLineId });
                return count == 1;
            }, ct);

            await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
            Assert.Equal(1, orderingApi.CallCount);

            // Submit review via dispatcher -> Pending + outbox ReviewSubmitted
            Guid reviewId;
            await using (AsyncServiceScope scope = sp.CreateAsyncScope())
            {
                IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
                Result<CreateReviewResponse> first = await dispatcher.SendAsync(
                    new CreateReviewRequest(buyerId, orderLineId, 5, "Awesome", "Exceeded expectations", "Sara"),
                    ct);
                Assert.True(first.IsSuccess);
                Assert.Equal(ReviewStatus.Pending, first.Value.Status);
                reviewId = first.Value.ReviewId;

                // Second review for same order line -> 409 Conflict
                Result<CreateReviewResponse> duplicate = await dispatcher.SendAsync(
                    new CreateReviewRequest(buyerId, orderLineId, 3, "Second", "Should conflict"),
                    ct);
                Assert.True(duplicate.IsFailure);
                Assert.Equal(ErrorType.Conflict, duplicate.Error.Type);

                // Approve moderation -> ReviewPublished outbox
                Result<ModerateReviewResponse> moderated = await dispatcher.SendAsync(
                    new ModerateReviewRequest(reviewId, moderatorId, Approve: true, Reason: null),
                    ct);
                Assert.True(moderated.IsSuccess);
                Assert.Equal(ReviewStatus.Approved, moderated.Value.Status);

                // Dapper query & IReviewsApi summary
                Result<ListProductReviewsResponse> list = await dispatcher.SendAsync(
                    new ListProductReviewsRequest(productId, 1, 10),
                    ct);
                Assert.True(list.IsSuccess, list.IsFailure ? $"{list.Error.Code}: {list.Error.Description}" : string.Empty);
                Assert.Single(list.Value.Items);
                Assert.Equal("Sara", list.Value.Items[0].AuthorDisplayName);

                IReviewsApi reviewsApi = scope.ServiceProvider.GetRequiredService<IReviewsApi>();
                ProductRatingSummaryDto apiSummary = await reviewsApi.GetProductRatingSummaryAsync(productId, ct);
                Assert.Equal(5.00m, apiSummary.AverageRating);
                Assert.Equal(1, apiSummary.ReviewCount);
            }

            // Publish UserAnonymized -> author anonymized in reviews
            Guid anonEventId = Guid.CreateVersion7(now);
            await publisher.PublishAsync(
                new UserAnonymizedIntegrationEvent(anonEventId, now.AddMinutes(1), buyerId),
                new PublishContext(
                    Module: "identity",
                    AggregateId: buyerId.ToString("D"),
                    AggregateVersion: 1,
                    EventType: ReviewsConsumers.UserAnonymizedEventType,
                    Version: 1,
                    RoutingKey: ReviewsConsumers.UserAnonymizedEventType,
                    EventId: anonEventId,
                    OccurredAt: now.AddMinutes(1)),
                ct);

            await WaitUntilAsync(async () =>
            {
                await using NpgsqlConnection conn = new(pgConnectionString);
                bool? anonymized = await conn.ExecuteScalarAsync<bool?>(
                    "SELECT is_anonymized FROM reviews.reviews WHERE id = @ReviewId;",
                    new { ReviewId = reviewId });
                return anonymized == true;
            }, ct);

            await using (AsyncServiceScope verifyScope = sp.CreateAsyncScope())
            {
                IDispatcher dispatcher = verifyScope.ServiceProvider.GetRequiredService<IDispatcher>();
                Result<ListProductReviewsResponse> listAfterAnon = await dispatcher.SendAsync(
                    new ListProductReviewsRequest(productId, 1, 10),
                    ct);
                Assert.True(listAfterAnon.IsSuccess);
                Assert.Single(listAfterAnon.Value.Items);
                Assert.Equal("Deleted User", listAfterAnon.Value.Items[0].AuthorDisplayName);
                Assert.True(listAfterAnon.Value.Items[0].IsAnonymized);

                Result<GetRatingSummaryResponse> summary = await dispatcher.SendAsync(
                    new GetRatingSummaryRequest(productId),
                    ct);
                Assert.True(summary.IsSuccess);
                Assert.Equal(5.00m, summary.Value.AverageRating);

                await using NpgsqlConnection conn = new(pgConnectionString);
                int outboxCount = await conn.ExecuteScalarAsync<int>(
                    "SELECT COUNT(*) FROM reviews.outbox_messages WHERE type IN (@Submitted, @Published);",
                    new { Submitted = ReviewEventTypes.ReviewSubmitted, Published = ReviewEventTypes.ReviewPublished });
                Assert.Equal(2, outboxCount);
            }
        }
        finally
        {
            await consumerHost.StopAsync(ct);
        }
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> predicate, CancellationToken ct)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            if (await predicate())
            {
                return;
            }

            await Task.Delay(100, ct);
        }

        Assert.Fail("Condition was not satisfied within timeout.");
    }

    private sealed class StubOrderingApi(SubOrderSummaryDto subOrder) : IOrderingApi
    {
        public int CallCount { get; private set; }

        public Task<SubOrderSummaryDto?> GetSubOrderSummaryAsync(Guid subOrderId, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult<SubOrderSummaryDto?>(subOrder.SubOrderId == subOrderId ? subOrder : null);
        }

        public Task<bool> HasBuyerDeliveredSkuAsync(Guid buyerId, Guid skuId, CancellationToken cancellationToken)
            => Task.FromResult(false);
    }

    private sealed class StubCatalogApi(VariantSummaryDto variant) : ICatalogApi
    {
        public Task<ProductSummaryDto?> GetProductAsync(Guid productId, CancellationToken cancellationToken)
            => Task.FromResult<ProductSummaryDto?>(null);

        public Task<VariantSummaryDto?> GetVariantAsync(Guid variantId, CancellationToken cancellationToken)
            => Task.FromResult<VariantSummaryDto?>(variant.VariantId == variantId ? variant : null);

        public Task<IReadOnlyList<VariantSummaryDto>> GetVariantsByIdsAsync(IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<VariantSummaryDto>>(variantIds.Contains(variant.VariantId) ? [variant] : []);

        public Task<CategoryDto?> GetCategoryAsync(Guid categoryId, CancellationToken cancellationToken)
            => Task.FromResult<CategoryDto?>(null);
    }
}
