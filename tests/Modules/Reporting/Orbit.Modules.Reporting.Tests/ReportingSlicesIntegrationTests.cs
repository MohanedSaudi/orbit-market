using System.Text.Json;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Reporting.AdminDashboard;
using Orbit.Modules.Reporting.FinanceTrialBalance;
using Orbit.Modules.Reporting.Persistence;
using Orbit.Modules.Reporting.RebuildProjection;
using Orbit.Modules.Reporting.VendorDashboard;

using Testcontainers.PostgreSql;

namespace Orbit.Modules.Reporting.Tests;

[Trait("Category", "Integration")]
public sealed class ReportingSlicesIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task RebuildProjection_ReplaysInboxAtomically_AndDashboardsAndTrialBalanceReturnExpectedData()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:18-alpine").Build();
        await postgres.StartAsync(ct);

        string connString = postgres.GetConnectionString();
        DateTimeOffset occurredAt = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset nowUtc = occurredAt.AddSeconds(15);
        DateOnly metricDate = DateOnly.FromDateTime(occurredAt.UtcDateTime);
        Guid vendorId = Guid.CreateVersion7(occurredAt);
        Guid buyerId = Guid.CreateVersion7(occurredAt);
        Guid orderGroupId = Guid.CreateVersion7(occurredAt);
        Guid subOrderId = Guid.CreateVersion7(occurredAt);
        Guid paymentIntentId = Guid.CreateVersion7(occurredAt);

        StubPaymentsApi paymentsApi = new(
            new VendorBalanceDto(vendorId, "EGP", 72_000, 18_000, nowUtc),
            new TrialBalanceDto(
                nowUtc,
                "EGP",
                80_000,
                80_000,
                [
                    new TrialBalanceLineDto(Guid.CreateVersion7(occurredAt), "1010", "Cash", "Asset", 80_000, 0),
                    new TrialBalanceLineDto(Guid.CreateVersion7(occurredAt), "2010", "VendorPayable", "Liability", 0, 80_000),
                ]));

        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(new FakeTimeProvider(nowUtc));
        services.AddSingleton<IPaymentsApi>(paymentsApi);
        services.AddReportingModule(connString);

        await using ServiceProvider sp = services.BuildServiceProvider();

        await using (AsyncServiceScope migrateScope = sp.CreateAsyncScope())
        {
            ReportingDbContext db = migrateScope.ServiceProvider.GetRequiredService<ReportingDbContext>();
            await db.Database.MigrateAsync(ct);
        }

        // Seed processed inbox events directly in reporting.inbox_messages (simulating prior RabbitMQ ingestion)
        await using (NpgsqlConnection conn = new(connString))
        {
            await conn.OpenAsync(ct);

            await SeedInboxEventAsync(
                conn,
                OrderingEventTypes.CheckoutStarted,
                orderGroupId,
                occurredAt,
                new CheckoutStartedIntegrationEvent(Guid.CreateVersion7(occurredAt), occurredAt, orderGroupId, buyerId, Guid.CreateVersion7(occurredAt), occurredAt.AddMinutes(10)),
                ct);
            await SeedInboxEventAsync(
                conn,
                OrderingEventTypes.OrderGroupPlaced,
                orderGroupId,
                occurredAt.AddSeconds(1),
                new OrderGroupPlacedIntegrationEvent(Guid.CreateVersion7(occurredAt), occurredAt.AddSeconds(1), orderGroupId, buyerId, paymentIntentId, null, 80_000, "EGP", [], [subOrderId]),
                ct);
            await SeedInboxEventAsync(
                conn,
                OrderingEventTypes.OrderCompleted,
                subOrderId,
                occurredAt.AddSeconds(2),
                new OrderCompletedIntegrationEvent(Guid.CreateVersion7(occurredAt), occurredAt.AddSeconds(2), subOrderId, orderGroupId, buyerId, vendorId, 80_000, "EGP"),
                ct);
            await SeedInboxEventAsync(
                conn,
                PaymentsEventTypes.PaymentCaptured,
                paymentIntentId,
                occurredAt.AddSeconds(3),
                new PaymentCapturedIntegrationEvent(Guid.CreateVersion7(occurredAt), occurredAt.AddSeconds(3), paymentIntentId, orderGroupId, buyerId, 80_000, 80_000, "EGP", "paymob", "cap-1"),
                ct);
            await SeedInboxEventAsync(
                conn,
                PaymentsEventTypes.CommissionCharged,
                subOrderId,
                occurredAt.AddSeconds(4),
                new CommissionChargedIntegrationEvent(Guid.CreateVersion7(occurredAt), occurredAt.AddSeconds(4), Guid.CreateVersion7(occurredAt), subOrderId, vendorId, 8_000, "EGP"),
                ct);
            await SeedInboxEventAsync(
                conn,
                PaymentsEventTypes.EscrowReleased,
                subOrderId,
                occurredAt.AddSeconds(5),
                new EscrowReleasedIntegrationEvent(Guid.CreateVersion7(occurredAt), occurredAt.AddSeconds(5), Guid.CreateVersion7(occurredAt), subOrderId, vendorId, 72_000, "EGP"),
                ct);

            // Insert bogus stale row that RebuildProjection must wipe before replay
            await conn.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO reporting.daily_vendor_sales
                    (sale_date, vendor_id, currency_code, completed_order_count, gross_sales_minor_units, last_projected_at)
                VALUES (CAST(@SaleDate AS date), @VendorId, 'EGP', 99, 999999, @LastProjectedAt);
                """,
                new { SaleDate = "2026-12-06", VendorId = vendorId, LastProjectedAt = occurredAt.AddHours(-3) },
                cancellationToken: ct));
        }

        await using AsyncServiceScope scope = sp.CreateAsyncScope();
        IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        Result<RebuildProjectionResponse> rebuildResult = await dispatcher.SendAsync(
            new RebuildProjectionRequest("all"),
            ct);
        Assert.True(rebuildResult.IsSuccess);
        Assert.Equal(6, rebuildResult.Value.EventsReplayed);
        Assert.Equal(ReportingProjectionTargets.IndividualProjections.Count, rebuildResult.Value.RebuiltProjections.Count);

        Result<VendorDashboardResponse> vendorResult = await dispatcher.SendAsync(
            new VendorDashboardRequest(vendorId, metricDate, metricDate, "EGP"),
            ct);
        Assert.True(vendorResult.IsSuccess);
        Assert.Equal(1, vendorResult.Value.TodaySales.CompletedOrderCount);
        Assert.Equal(80_000, vendorResult.Value.TodaySales.GrossSalesMinorUnits);
        Assert.Equal(8_000, vendorResult.Value.TodaySales.CommissionMinorUnits);
        Assert.Equal(72_000, vendorResult.Value.TodaySales.EscrowReleasedMinorUnits);
        Assert.Equal(90_000, vendorResult.Value.PayoutForecast.ProjectedNextPayoutMinorUnits);
        Assert.True(vendorResult.Value.IsFresh);
        Assert.Equal(nowUtc, vendorResult.Value.AsOfUtc);

        Result<AdminDashboardResponse> adminResult = await dispatcher.SendAsync(
            new AdminDashboardRequest(metricDate, metricDate, "EGP"),
            ct);
        Assert.True(adminResult.IsSuccess);
        Assert.Equal(80_000, adminResult.Value.Gmv.CapturedGmvMinorUnits);
        Assert.Equal(1, adminResult.Value.Funnel.CheckoutsStarted);
        Assert.Equal(1, adminResult.Value.Funnel.OrdersCompleted);
        Assert.Equal(0.10m, adminResult.Value.TakeRate.GrossTakeRate);
        Assert.True(adminResult.Value.IsFresh);

        Result<FinanceTrialBalanceResponse> tbResult = await dispatcher.SendAsync(
            new FinanceTrialBalanceRequest(nowUtc, "EGP"),
            ct);
        Assert.True(tbResult.IsSuccess);
        Assert.True(tbResult.Value.IsBalanced);
        Assert.Equal(80_000, tbResult.Value.TotalDebitsMinorUnits);
        Assert.Equal(2, tbResult.Value.Lines.Count);
    }

    private static Task<int> SeedInboxEventAsync<TEvent>(
        NpgsqlConnection conn,
        string eventType,
        Guid aggregateId,
        DateTimeOffset occurredAt,
        TEvent payload,
        CancellationToken ct)
        => conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO reporting.inbox_messages
                (event_id, type, version, occurred_at, aggregate_id, aggregate_version, payload, processed_at)
            VALUES
                (@EventId, @Type, 1, @OccurredAt, @AggregateId, 1, CAST(@Payload AS jsonb), @ProcessedAt);
            """,
            new
            {
                EventId = Guid.CreateVersion7(occurredAt),
                Type = eventType,
                OccurredAt = occurredAt,
                AggregateId = aggregateId.ToString("D"),
                Payload = JsonSerializer.Serialize(payload, JsonOptions),
                ProcessedAt = occurredAt.AddSeconds(1),
            },
            cancellationToken: ct));

    private sealed class StubPaymentsApi(VendorBalanceDto balance, TrialBalanceDto trialBalance) : IPaymentsApi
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
            => Task.FromResult<VendorBalanceDto?>(balance);

        public Task<TrialBalanceDto> GetTrialBalanceAsync(DateTimeOffset asOfUtc, string currencyCode, CancellationToken cancellationToken)
            => Task.FromResult(trialBalance);
    }
}
