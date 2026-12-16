using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;

using Dapper;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Contracts;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Reviews.Consumers;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;

using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace Orbit.Modules.Reviews.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class ReviewsSecurityIntegrationTests
{
    [Fact]
    public async Task HttpSecurityAndModeration_EnforcesVerifiedBuyer403_Duplicate409_AndModeratorApproval()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        await using PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:18-alpine").Build();
        await using RabbitMqContainer rabbitMq = new RabbitMqBuilder("rabbitmq:4.0-alpine").Build();
        await Task.WhenAll(postgres.StartAsync(ct), rabbitMq.StartAsync(ct));

        string pgConn = postgres.GetConnectionString();
        string rmqConn = rabbitMq.GetConnectionString();
        DateTimeOffset now = new(2026, 12, 16, 15, 0, 0, TimeSpan.Zero);
        FixedTimeProvider clock = new(now);

        Guid subOrderId = Guid.CreateVersion7(now);
        Guid verifiedBuyerId = Guid.CreateVersion7(now);
        Guid unverifiedBuyerId = Guid.CreateVersion7(now);
        Guid moderatorId = Guid.CreateVersion7(now);
        Guid storeId = Guid.CreateVersion7(now);
        Guid skuId = Guid.CreateVersion7(now);
        Guid productId = Guid.CreateVersion7(now);
        Guid line1Id = Guid.CreateVersion7(now);
        Guid line2Id = Guid.CreateVersion7(now);
        Guid undeliveredLineId = Guid.CreateVersion7(now);

        StubOrderingApi orderingApi = new(new SubOrderSummaryDto(
            subOrderId,
            Guid.CreateVersion7(now),
            verifiedBuyerId,
            storeId,
            "Delivered",
            2000,
            50,
            2050,
            "EGP",
            new OrderAddressDto("Buyer", "+201000000000", "1 St", null, "Cairo", "C", null, "EG"),
            now.AddDays(-2),
            now.AddDays(12),
            [
                new OrderLineDto(line1Id, skuId, "SKU-1", 1, false, new OrderLinePriceSnapshotDto(1000, 1000, 0, 1000, 0.14m, 140, 0.1m, "EGP", now)),
                new OrderLineDto(line2Id, skuId, "SKU-1", 1, false, new OrderLinePriceSnapshotDto(1000, 1000, 0, 1000, 0.14m, 140, 0.1m, "EGP", now)),
            ]));
        StubCatalogApi catalogApi = new(
            new VariantSummaryDto(skuId, productId, storeId, "SKU-1", new LocalizedTextDto("Phone", "هاتف"), new Dictionary<string, string>(), true));

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddProblemDetails();
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddSingleton<IOrderingApi>(orderingApi);
        builder.Services.AddSingleton<ICatalogApi>(catalogApi);
        builder.Services.AddOrbitPersistence();
        builder.Services.AddAuthentication(HeaderAuthHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, HeaderAuthHandler>(HeaderAuthHandler.SchemeName, _ => { });
        builder.Services.AddReviewsAuthorization();
        builder.Services.AddReviewsModule(pgConn);
        builder.Services.AddOrbitRabbitMqPublisher(new RabbitMqOptions { ConnectionString = rmqConn });
        builder.Services.AddOrbitRabbitMqConsumer(new RabbitMqConsumerOptions(), r => r.RegisterReviewsConsumedEvents());
        builder.Services.AddReviewsConsumers();

        await using WebApplication app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapReviewsEndpoints();

        Type dbContextType = typeof(ReviewsModule).Assembly.GetType("Orbit.Modules.Reviews.Persistence.ReviewsDbContext", throwOnError: true)!;
        await using (AsyncServiceScope scope = app.Services.CreateAsyncScope())
        {
            DbContext db = (DbContext)scope.ServiceProvider.GetRequiredService(dbContextType);
            await db.Database.MigrateAsync(ct);
        }

        RabbitMqTopologyInitializer topology = app.Services.GetRequiredService<RabbitMqTopologyInitializer>();
        await topology.InitializeAsync(
            ["fulfillment", "identity"],
            [
                new ConsumerQueueTopology("fulfillment", ReviewsConsumers.FulfillmentQueueName, [FulfillmentEventTypes.ShipmentDelivered]),
                new ConsumerQueueTopology("identity", ReviewsConsumers.IdentityQueueName, [ReviewsConsumers.UserAnonymizedEventType]),
            ],
            ct);

        await app.StartAsync(ct);
        RabbitMqConsumerHost consumerHost = app.Services.GetServices<IHostedService>().OfType<RabbitMqConsumerHost>().Single();
        await consumerHost.WaitUntilReadyAsync(ct);

        try
        {
            IPublishEndpoint publisher = app.Services.GetRequiredService<IPublishEndpoint>();
            Guid deliveredEventId = Guid.CreateVersion7(now);
            await publisher.PublishAsync(
                new ShipmentDeliveredIntegrationEvent(deliveredEventId, now, Guid.CreateVersion7(now), subOrderId, "ARAMEX", "TRK-77", now),
                new PublishContext("fulfillment", subOrderId.ToString("D"), 1, FulfillmentEventTypes.ShipmentDelivered, 1, FulfillmentEventTypes.ShipmentDelivered, deliveredEventId, now),
                ct);

            await WaitUntilAsync(async () =>
            {
                await using NpgsqlConnection conn = new(pgConn);
                int count = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM reviews.delivered_order_lines WHERE sub_order_id = @SubOrderId;", new { SubOrderId = subOrderId });
                return count == 2;
            }, ct);

            using HttpClient client = app.GetTestClient();

            // 1. Unauthenticated -> 401; unverified buyer (different buyer) -> 403; undelivered line -> 422.
            using (HttpResponseMessage unauth = await client.PostAsJsonAsync("/api/v1/reviews", new { orderLineId = line1Id, rating = 5, title = "NoAuth", body = "Blocked" }, ct))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);
            }

            using (HttpResponseMessage unverified = await SendAsAsync(client, HttpMethod.Post, "/api/v1/reviews", unverifiedBuyerId, "Buyer", new { orderLineId = line1Id, rating = 5, title = "Hijack", body = "Not my order" }, ct))
            {
                Assert.Equal(HttpStatusCode.Forbidden, unverified.StatusCode);
            }

            using (HttpResponseMessage undelivered = await SendAsAsync(client, HttpMethod.Post, "/api/v1/reviews", verifiedBuyerId, "Buyer", new { orderLineId = undeliveredLineId, rating = 5, title = "Early", body = "Not delivered" }, ct))
            {
                Assert.Equal(HttpStatusCode.UnprocessableEntity, undelivered.StatusCode);
            }

            // 2. Verified buyer creates review -> 201 Pending; duplicate order-line review -> 409 Conflict.
            Guid review1Id;
            using (HttpResponseMessage created = await SendAsAsync(client, HttpMethod.Post, "/api/v1/reviews", verifiedBuyerId, "Buyer", new { orderLineId = line1Id, rating = 5, title = "Solid", body = "Works great", authorDisplayName = "Mona" }, ct))
            {
                Assert.Equal(HttpStatusCode.Created, created.StatusCode);
                using JsonDocument doc = JsonDocument.Parse(await created.Content.ReadAsStringAsync(ct));
                review1Id = doc.RootElement.GetProperty("reviewId").GetGuid();
                Assert.Equal(0, doc.RootElement.GetProperty("status").GetInt32());
            }

            using (HttpResponseMessage duplicate = await SendAsAsync(client, HttpMethod.Post, "/api/v1/reviews", verifiedBuyerId, "Buyer", new { orderLineId = line1Id, rating = 2, title = "Dup", body = "Second try" }, ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
            }

            // 3. Pending review hidden from public reads; Buyer cannot moderate (403); Moderator approves (200) -> visible.
            using (JsonDocument preModList = JsonDocument.Parse(await client.GetStringAsync($"/api/v1/reviews/products/{productId:D}", ct)))
            {
                Assert.Empty(preModList.RootElement.GetProperty("items").EnumerateArray());
            }

            using (HttpResponseMessage buyerMod = await SendAsAsync(client, HttpMethod.Post, $"/api/v1/reviews/{review1Id:D}/moderate", verifiedBuyerId, "Buyer", new { approve = true, reason = (string?)null }, ct))
            {
                Assert.Equal(HttpStatusCode.Forbidden, buyerMod.StatusCode);
            }

            using (HttpResponseMessage approved = await SendAsAsync(client, HttpMethod.Post, $"/api/v1/reviews/{review1Id:D}/moderate", moderatorId, "Moderator", new { approve = true, reason = (string?)null }, ct))
            {
                Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
            }

            // 4. Second line rejected by Moderator stays hidden; outbox captures Submitted + Published + Rejected.
            Guid review2Id;
            using (HttpResponseMessage created2 = await SendAsAsync(client, HttpMethod.Post, "/api/v1/reviews", verifiedBuyerId, "Buyer", new { orderLineId = line2Id, rating = 1, title = "Spam", body = "http://spam" }, ct))
            {
                Assert.Equal(HttpStatusCode.Created, created2.StatusCode);
                using JsonDocument doc2 = JsonDocument.Parse(await created2.Content.ReadAsStringAsync(ct));
                review2Id = doc2.RootElement.GetProperty("reviewId").GetGuid();
            }

            using (HttpResponseMessage rejected = await SendAsAsync(client, HttpMethod.Post, $"/api/v1/reviews/{review2Id:D}/moderate", moderatorId, "Moderator", new { approve = false, reason = "Spam link" }, ct))
            {
                Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
            }

            using (JsonDocument postModList = JsonDocument.Parse(await client.GetStringAsync($"/api/v1/reviews/products/{productId:D}", ct)))
            {
                JsonElement items = postModList.RootElement.GetProperty("items");
                Assert.Equal(1, items.GetArrayLength());
                Assert.Equal(review1Id, items[0].GetProperty("reviewId").GetGuid());
            }

            using (JsonDocument summary = JsonDocument.Parse(await client.GetStringAsync($"/api/v1/reviews/products/{productId:D}/rating-summary", ct)))
            {
                Assert.Equal(5.00m, summary.RootElement.GetProperty("averageRating").GetDecimal());
                Assert.Equal(1, summary.RootElement.GetProperty("reviewCount").GetInt32());
            }

            await using NpgsqlConnection dbConn = new(pgConn);
            int outboxCount = await dbConn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM reviews.outbox_messages WHERE type IN (@Sub, @Pub, @Rej);",
                new { Sub = ReviewEventTypes.ReviewSubmitted, Pub = ReviewEventTypes.ReviewPublished, Rej = ReviewEventTypes.ReviewRejected });
            Assert.Equal(4, outboxCount);
        }
        finally
        {
            await app.StopAsync(ct);
        }
    }

    private static async Task<HttpResponseMessage> SendAsAsync(HttpClient client, HttpMethod method, string path, Guid userId, string role, object body, CancellationToken ct)
    {
        using HttpRequestMessage req = new(method, path) { Content = JsonContent.Create(body) };
        req.Headers.Add(HeaderAuthHandler.UserIdHeader, userId.ToString("D"));
        req.Headers.Add(HeaderAuthHandler.RoleHeader, role);
        return await client.SendAsync(req, ct);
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

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class HeaderAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "TestHeader";
        public const string UserIdHeader = "X-Test-User-Id";
        public const string RoleHeader = "X-Test-Role";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(UserIdHeader, out var uid) || string.IsNullOrWhiteSpace(uid.ToString()))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            List<Claim> claims = [new("sub", uid.ToString()), new("user_id", uid.ToString())];
            if (Request.Headers.TryGetValue(RoleHeader, out var role) && !string.IsNullOrWhiteSpace(role.ToString()))
            {
                claims.Add(new Claim(ClaimTypes.Role, role.ToString()));
            }

            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName)), SchemeName)));
        }
    }

    private sealed class StubOrderingApi(SubOrderSummaryDto subOrder) : IOrderingApi
    {
        public Task<SubOrderSummaryDto?> GetSubOrderSummaryAsync(Guid subOrderId, CancellationToken cancellationToken)
            => Task.FromResult<SubOrderSummaryDto?>(subOrder.SubOrderId == subOrderId ? subOrder : null);

        public Task<bool> HasBuyerDeliveredSkuAsync(Guid buyerId, Guid skuId, CancellationToken cancellationToken)
            => Task.FromResult(false);
    }

    private sealed class StubCatalogApi(VariantSummaryDto variant) : ICatalogApi
    {
        public Task<ProductSummaryDto?> GetProductAsync(Guid productId, CancellationToken cancellationToken) => Task.FromResult<ProductSummaryDto?>(null);

        public Task<VariantSummaryDto?> GetVariantAsync(Guid variantId, CancellationToken cancellationToken)
            => Task.FromResult<VariantSummaryDto?>(variant.VariantId == variantId ? variant : null);

        public Task<IReadOnlyList<VariantSummaryDto>> GetVariantsByIdsAsync(IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<VariantSummaryDto>>(variantIds.Contains(variant.VariantId) ? [variant] : []);

        public Task<CategoryDto?> GetCategoryAsync(Guid categoryId, CancellationToken cancellationToken) => Task.FromResult<CategoryDto?>(null);
    }
}
