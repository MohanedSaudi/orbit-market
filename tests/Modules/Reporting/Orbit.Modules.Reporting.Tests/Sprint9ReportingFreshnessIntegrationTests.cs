using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;

using Dapper;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Reporting.AdminDashboard;
using Orbit.Modules.Reporting.Consumers;
using Orbit.Modules.Reporting.Persistence;
using Orbit.Modules.Reporting.VendorDashboard;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;

using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace Orbit.Modules.Reporting.Tests;

[Trait("Category", "Integration")]
public sealed class Sprint9ReportingFreshnessIntegrationTests
{
    [Fact]
    public async Task Dashboards_ConsumeOrderAndPaymentEventsViaRabbitMq_AndSurfaceAsOfFreshnessWithin60Seconds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        await using PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:18-alpine").Build();
        await using RabbitMqContainer rabbitMq = new RabbitMqBuilder("rabbitmq:4.0-management-alpine").Build();
        await Task.WhenAll(postgres.StartAsync(ct), rabbitMq.StartAsync(ct));

        string pgConnectionString = postgres.GetConnectionString();
        string rmqConnectionString = rabbitMq.GetConnectionString();

        DateTimeOffset occurredAt = new(2026, 12, 6, 14, 0, 0, TimeSpan.Zero);
        DateTimeOffset projectedAt1 = occurredAt.AddSeconds(3);
        FakeTimeProvider clock = new(projectedAt1);

        Guid vendorId = Guid.CreateVersion7(occurredAt);
        Guid ownerUserId = Guid.CreateVersion7(occurredAt);
        Guid adminUserId = Guid.CreateVersion7(occurredAt);
        Guid buyerId = Guid.CreateVersion7(occurredAt);

        StubVendorsApi vendorsApi = new();
        vendorsApi.AddMembership(vendorId, ownerUserId);
        StubPaymentsApi paymentsApi = new(clock, availableMinorUnits: 90_000, escrowHeldMinorUnits: 15_000);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();

        builder.Services.AddProblemDetails();
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddSingleton<IPaymentsApi>(paymentsApi);
        builder.Services.AddSingleton<IVendorsApi>(vendorsApi);
        builder.Services.AddReportingModule(pgConnectionString);
        builder.Services.AddOrbitRabbitMqPublisher(new RabbitMqOptions { ConnectionString = rmqConnectionString });
        builder.Services.AddOrbitRabbitMqConsumer(
            new RabbitMqConsumerOptions(),
            registry => registry.RegisterReportingConsumedEvents());
        builder.Services.AddReportingConsumers();
        builder.Services
            .AddAuthentication(TestAuthHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
        builder.Services.AddReportingAuthorization();

        await using WebApplication app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapReportingEndpoints();

        await using (AsyncServiceScope migrateScope = app.Services.CreateAsyncScope())
        {
            ReportingDbContext db = migrateScope.ServiceProvider.GetRequiredService<ReportingDbContext>();
            await db.Database.MigrateAsync(ct);
        }

        RabbitMqTopologyInitializer topology = app.Services.GetRequiredService<RabbitMqTopologyInitializer>();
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

        await app.StartAsync(ct);
        using HttpClient client = new() { BaseAddress = new Uri(app.Urls.First()) };

        try
        {
            IPublishEndpoint publisher = app.Services.GetRequiredService<IPublishEndpoint>();

            Guid orderGroup1 = Guid.CreateVersion7(occurredAt);
            Guid subOrder1 = Guid.CreateVersion7(occurredAt);
            Guid paymentIntent1 = Guid.CreateVersion7(occurredAt);

            await PublishAsync(
                publisher,
                "ordering",
                OrderingEventTypes.CheckoutStarted,
                orderGroup1,
                occurredAt,
                new CheckoutStartedIntegrationEvent(Guid.CreateVersion7(occurredAt), occurredAt, orderGroup1, buyerId, Guid.CreateVersion7(occurredAt), occurredAt.AddMinutes(10)),
                ct);
            await PublishAsync(
                publisher,
                "ordering",
                OrderingEventTypes.OrderGroupPlaced,
                orderGroup1,
                occurredAt,
                new OrderGroupPlacedIntegrationEvent(Guid.CreateVersion7(occurredAt), occurredAt, orderGroup1, buyerId, paymentIntent1, null, 100_000, "EGP", [], [subOrder1]),
                ct);
            await PublishAsync(
                publisher,
                "ordering",
                OrderingEventTypes.OrderCompleted,
                subOrder1,
                occurredAt,
                new OrderCompletedIntegrationEvent(Guid.CreateVersion7(occurredAt), occurredAt, subOrder1, orderGroup1, buyerId, vendorId, 100_000, "EGP"),
                ct);
            await PublishAsync(
                publisher,
                "payments",
                PaymentsEventTypes.PaymentCaptured,
                paymentIntent1,
                occurredAt,
                new PaymentCapturedIntegrationEvent(Guid.CreateVersion7(occurredAt), occurredAt, paymentIntent1, orderGroup1, buyerId, 100_000, 100_000, "EGP", "paymob", "s9-cap-1"),
                ct);
            await PublishAsync(
                publisher,
                "payments",
                PaymentsEventTypes.CommissionCharged,
                subOrder1,
                occurredAt,
                new CommissionChargedIntegrationEvent(Guid.CreateVersion7(occurredAt), occurredAt, Guid.CreateVersion7(occurredAt), subOrder1, vendorId, 10_000, "EGP"),
                ct);
            await PublishAsync(
                publisher,
                "payments",
                PaymentsEventTypes.EscrowReleased,
                subOrder1,
                occurredAt,
                new EscrowReleasedIntegrationEvent(Guid.CreateVersion7(occurredAt), occurredAt, Guid.CreateVersion7(occurredAt), subOrder1, vendorId, 90_000, "EGP"),
                ct);

            await WaitForInboxCountAsync(pgConnectionString, expectedCount: 6, ct);

            // 30s after projection: both vendor and admin dashboards must report IsFresh == true and as_of <= 60s.
            clock.Advance(TimeSpan.FromSeconds(30));
            DateOnly metricDate = DateOnly.FromDateTime(occurredAt.UtcDateTime);

            using (HttpResponseMessage vendorResp = await GetAsync(
                client,
                $"/api/v1/reporting/vendors/{vendorId:D}/dashboard?fromDate={metricDate:yyyy-MM-dd}&toDate={metricDate:yyyy-MM-dd}&currency=EGP",
                ownerUserId,
                "VendorOwner",
                ct))
            {
                Assert.Equal(HttpStatusCode.OK, vendorResp.StatusCode);
                VendorDashboardResponse? vendor = await vendorResp.Content.ReadFromJsonAsync<VendorDashboardResponse>(ct);
                Assert.NotNull(vendor);
                Assert.True(vendor.IsFresh);
                Assert.Equal(60, vendor.MaxStalenessSeconds);
                Assert.Equal(projectedAt1, vendor.AsOfUtc);
                Assert.True((clock.GetUtcNow() - vendor.AsOfUtc) <= TimeSpan.FromSeconds(60));
                Assert.Equal(100_000, vendor.TodaySales.GrossSalesMinorUnits);
                Assert.Equal(105_000, vendor.PayoutForecast.ProjectedNextPayoutMinorUnits);
            }

            using (HttpResponseMessage adminResp = await GetAsync(
                client,
                $"/api/v1/reporting/admin/dashboard?fromDate={metricDate:yyyy-MM-dd}&toDate={metricDate:yyyy-MM-dd}&currency=EGP",
                adminUserId,
                "Admin",
                ct))
            {
                Assert.Equal(HttpStatusCode.OK, adminResp.StatusCode);
                AdminDashboardResponse? admin = await adminResp.Content.ReadFromJsonAsync<AdminDashboardResponse>(ct);
                Assert.NotNull(admin);
                Assert.True(admin.IsFresh);
                Assert.Equal(60, admin.MaxStalenessSeconds);
                Assert.Equal(projectedAt1, admin.AsOfUtc);
                Assert.True((clock.GetUtcNow() - admin.AsOfUtc) <= TimeSpan.FromSeconds(60));
                Assert.Equal(100_000, admin.Gmv.CapturedGmvMinorUnits);
                Assert.Equal(1, admin.Funnel.OrdersCompleted);
                Assert.Equal(10_000, admin.TakeRate.CommissionMinorUnits);
            }

            // Advance 31s more (61s since projection): dashboards must surface IsFresh == false.
            clock.Advance(TimeSpan.FromSeconds(31));

            using (HttpResponseMessage staleVendorResp = await GetAsync(
                client,
                $"/api/v1/reporting/vendors/{vendorId:D}/dashboard?fromDate={metricDate:yyyy-MM-dd}&toDate={metricDate:yyyy-MM-dd}&currency=EGP",
                ownerUserId,
                "VendorOwner",
                ct))
            {
                Assert.Equal(HttpStatusCode.OK, staleVendorResp.StatusCode);
                VendorDashboardResponse? staleVendor = await staleVendorResp.Content.ReadFromJsonAsync<VendorDashboardResponse>(ct);
                Assert.NotNull(staleVendor);
                Assert.False(staleVendor.IsFresh);
                Assert.True((clock.GetUtcNow() - staleVendor.AsOfUtc) > TimeSpan.FromSeconds(60));
            }

            using (HttpResponseMessage staleAdminResp = await GetAsync(
                client,
                $"/api/v1/reporting/admin/dashboard?fromDate={metricDate:yyyy-MM-dd}&toDate={metricDate:yyyy-MM-dd}&currency=EGP",
                adminUserId,
                "Admin",
                ct))
            {
                Assert.Equal(HttpStatusCode.OK, staleAdminResp.StatusCode);
                AdminDashboardResponse? staleAdmin = await staleAdminResp.Content.ReadFromJsonAsync<AdminDashboardResponse>(ct);
                Assert.NotNull(staleAdmin);
                Assert.False(staleAdmin.IsFresh);
            }

            // Publish fresh order + payment events over RabbitMQ and verify as_of recovers within 60s.
            DateTimeOffset projectedAt2 = clock.GetUtcNow();
            Guid orderGroup2 = Guid.CreateVersion7(projectedAt2);
            Guid subOrder2 = Guid.CreateVersion7(projectedAt2);
            Guid paymentIntent2 = Guid.CreateVersion7(projectedAt2);

            await PublishAsync(
                publisher,
                "ordering",
                OrderingEventTypes.OrderCompleted,
                subOrder2,
                projectedAt2,
                new OrderCompletedIntegrationEvent(Guid.CreateVersion7(projectedAt2), projectedAt2, subOrder2, orderGroup2, buyerId, vendorId, 50_000, "EGP"),
                ct);
            await PublishAsync(
                publisher,
                "payments",
                PaymentsEventTypes.PaymentCaptured,
                paymentIntent2,
                projectedAt2,
                new PaymentCapturedIntegrationEvent(Guid.CreateVersion7(projectedAt2), projectedAt2, paymentIntent2, orderGroup2, buyerId, 50_000, 50_000, "EGP", "paymob", "s9-cap-2"),
                ct);
            await PublishAsync(
                publisher,
                "payments",
                PaymentsEventTypes.CommissionCharged,
                subOrder2,
                projectedAt2,
                new CommissionChargedIntegrationEvent(Guid.CreateVersion7(projectedAt2), projectedAt2, Guid.CreateVersion7(projectedAt2), subOrder2, vendorId, 5_000, "EGP"),
                ct);
            await PublishAsync(
                publisher,
                "payments",
                PaymentsEventTypes.EscrowReleased,
                subOrder2,
                projectedAt2,
                new EscrowReleasedIntegrationEvent(Guid.CreateVersion7(projectedAt2), projectedAt2, Guid.CreateVersion7(projectedAt2), subOrder2, vendorId, 45_000, "EGP"),
                ct);

            await WaitForInboxCountAsync(pgConnectionString, expectedCount: 10, ct);

            clock.Advance(TimeSpan.FromSeconds(10));

            using HttpResponseMessage recoveredVendorResp = await GetAsync(
                client,
                $"/api/v1/reporting/vendors/{vendorId:D}/dashboard?fromDate={metricDate:yyyy-MM-dd}&toDate={metricDate:yyyy-MM-dd}&currency=EGP",
                ownerUserId,
                "VendorOwner",
                ct);
            Assert.Equal(HttpStatusCode.OK, recoveredVendorResp.StatusCode);
            VendorDashboardResponse? recoveredVendor = await recoveredVendorResp.Content.ReadFromJsonAsync<VendorDashboardResponse>(ct);
            Assert.NotNull(recoveredVendor);
            Assert.True(recoveredVendor.IsFresh);
            Assert.Equal(projectedAt2, recoveredVendor.AsOfUtc);
            Assert.Equal(150_000, recoveredVendor.TodaySales.GrossSalesMinorUnits);

            using HttpResponseMessage recoveredAdminResp = await GetAsync(
                client,
                $"/api/v1/reporting/admin/dashboard?fromDate={metricDate:yyyy-MM-dd}&toDate={metricDate:yyyy-MM-dd}&currency=EGP",
                adminUserId,
                "Admin",
                ct);
            Assert.Equal(HttpStatusCode.OK, recoveredAdminResp.StatusCode);
            AdminDashboardResponse? recoveredAdmin = await recoveredAdminResp.Content.ReadFromJsonAsync<AdminDashboardResponse>(ct);
            Assert.NotNull(recoveredAdmin);
            Assert.True(recoveredAdmin.IsFresh);
            Assert.Equal(projectedAt2, recoveredAdmin.AsOfUtc);
            Assert.Equal(150_000, recoveredAdmin.Gmv.CapturedGmvMinorUnits);
        }
        finally
        {
            await app.StopAsync(CancellationToken.None);
        }
    }

    private static Task<HttpResponseMessage> GetAsync(
        HttpClient client,
        string pathAndQuery,
        Guid userId,
        string role,
        CancellationToken ct)
    {
        HttpRequestMessage request = new(HttpMethod.Get, pathAndQuery);
        request.Headers.Add(TestAuthHandler.SubjectHeader, userId.ToString("D"));
        request.Headers.Add(TestAuthHandler.RoleHeader, role);
        return client.SendAsync(request, ct);
    }

    private static Task PublishAsync<TEvent>(
        IPublishEndpoint publisher,
        string module,
        string eventType,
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
                EventId: Guid.CreateVersion7(occurredAt),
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

    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "ReportingIntegrationTestAuth";
        public const string SubjectHeader = "X-Test-Sub";
        public const string RoleHeader = "X-Test-Role";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(SubjectHeader, out var sub) || string.IsNullOrWhiteSpace(sub.ToString()))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            List<Claim> claims = [new("user_id", sub.ToString()), new("sub", sub.ToString())];
            if (Request.Headers.TryGetValue(RoleHeader, out var role) && !string.IsNullOrWhiteSpace(role.ToString()))
            {
                claims.Add(new Claim(ClaimTypes.Role, role.ToString()));
            }

            ClaimsIdentity identity = new(claims, SchemeName);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
        }
    }

    private sealed class StubPaymentsApi(TimeProvider clock, long availableMinorUnits, long escrowHeldMinorUnits) : IPaymentsApi
    {
        public Task<InitiatePaymentResultDto> InitiatePaymentAsync(InitiatePaymentRequestDto request, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<PaymentOperationResultDto> CapturePaymentAsync(CapturePaymentRequestDto request, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<PaymentOperationResultDto> VoidAuthorizationAsync(VoidAuthorizationRequestDto request, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<PaymentOperationResultDto> RefundPaymentAsync(RefundPaymentRequestDto request, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<PaymentIntentDto?> GetPaymentIntentAsync(Guid paymentIntentId, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<VendorBalanceDto?> GetVendorBalanceAsync(Guid vendorId, string currencyCode, CancellationToken cancellationToken)
            => Task.FromResult<VendorBalanceDto?>(new VendorBalanceDto(vendorId, currencyCode, availableMinorUnits, escrowHeldMinorUnits, clock.GetUtcNow()));

        public Task<TrialBalanceDto> GetTrialBalanceAsync(DateTimeOffset asOfUtc, string currencyCode, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }

    private sealed class StubVendorsApi : IVendorsApi
    {
        private readonly ConcurrentDictionary<(Guid StoreId, Guid UserId), bool> _members = new();

        public void AddMembership(Guid storeId, Guid userId) => _members[(storeId, userId)] = true;

        public Task<StoreDto?> GetStoreAsync(Guid storeId, CancellationToken cancellationToken)
            => Task.FromResult<StoreDto?>(null);

        public Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken cancellationToken)
            => Task.FromResult(true);

        public Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken)
            => Task.FromResult(_members.ContainsKey((storeId, userId)));
    }
}
