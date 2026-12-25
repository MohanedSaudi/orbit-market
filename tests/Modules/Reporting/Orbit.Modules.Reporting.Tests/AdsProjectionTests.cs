using System.Data.Common;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Reporting.Consumers;
using Orbit.Modules.Reporting.Persistence;
using Orbit.Modules.Reporting.Projections;

namespace Orbit.Modules.Reporting.Tests;

public sealed class AdsProjectionTests
{
    [Fact]
    public void DailyAdCampaignMetricsRow_ComputesClicksInvalidClickRateAndRoas_SafelyOnZeroDenominators()
    {
        DateTimeOffset now = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);
        Guid storeId = Guid.CreateVersion7(now);
        Guid campaignId = Guid.CreateVersion7(now);

        DailyAdCampaignMetricsRow metrics = new(
            MetricDate: new DateOnly(2026, 12, 25),
            StoreId: storeId,
            CampaignId: campaignId,
            CurrencyCode: "EGP",
            ChargedClickCount: 8,
            InvalidClickCount: 2,
            SpendMinorUnits: 4_000,
            AttributedRevenueMinorUnits: 12_000,
            ActivationCount: 1,
            PauseCount: 0,
            BudgetExhaustedCount: 1,
            LastStatus: "BudgetExhausted",
            LastPauseReason: null,
            LastInvalidReason: "duplicate_click",
            LastProjectedAt: now);

        Assert.Equal(10, metrics.TotalClicks);
        Assert.Equal(0.2m, metrics.InvalidClickRate);
        Assert.Equal(3m, metrics.Roas);

        DailyAdCampaignMetricsRow zero = metrics with
        {
            ChargedClickCount = 0,
            InvalidClickCount = 0,
            SpendMinorUnits = 0,
            AttributedRevenueMinorUnits = 0,
        };

        Assert.Equal(0, zero.TotalClicks);
        Assert.Equal(0m, zero.InvalidClickRate);
        Assert.Equal(0m, zero.Roas);
    }

    [Fact]
    public async Task AdsConsumers_DispatchParameterizedReportingSchemaUpserts_ForAllSixEvents()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset occurredAt = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);
        FakeTimeProvider clock = new(occurredAt.AddSeconds(3));
        RecordingConsumerTransactionAccessor tx = new();

        DailyAdCampaignMetricsProjection campaignProjection = new(new StubConnectionFactory(), clock, tx);
        DailyAdPlacementExpiryProjection placementProjection = new(new StubConnectionFactory(), clock, tx);

        Guid storeId = Guid.CreateVersion7(occurredAt);
        Guid campaignId = Guid.CreateVersion7(occurredAt);
        Guid productId = Guid.CreateVersion7(occurredAt);

        await new OnCampaignActivatedHandler(campaignProjection).HandleAsync(
            CreateContext(
                AdsEventTypes.CampaignActivated,
                new CampaignActivatedIntegrationEvent(Guid.CreateVersion7(occurredAt), occurredAt, campaignId, storeId)),
            ct);

        await new OnAdClickChargedHandler(campaignProjection).HandleAsync(
            CreateContext(
                AdsEventTypes.AdClickCharged,
                new AdClickChargedIntegrationEvent(
                    Guid.CreateVersion7(occurredAt),
                    occurredAt,
                    Guid.CreateVersion7(occurredAt),
                    Guid.CreateVersion7(occurredAt),
                    campaignId,
                    storeId,
                    productId,
                    SlotPosition: 1,
                    ChargedAmountMinorUnits: 189,
                    CurrencyCode: "egp")),
            ct);

        await new OnInvalidClickDiscardedHandler(campaignProjection).HandleAsync(
            CreateContext(
                AdsEventTypes.InvalidClickDiscarded,
                new InvalidClickDiscardedIntegrationEvent(
                    Guid.CreateVersion7(occurredAt),
                    occurredAt,
                    Guid.CreateVersion7(occurredAt),
                    Guid.CreateVersion7(occurredAt),
                    campaignId,
                    storeId,
                    productId,
                    Reason: "bot_detected")),
            ct);

        await new OnCampaignPausedHandler(campaignProjection).HandleAsync(
            CreateContext(
                AdsEventTypes.CampaignPaused,
                new CampaignPausedIntegrationEvent(Guid.CreateVersion7(occurredAt), occurredAt, campaignId, storeId, "out_of_stock")),
            ct);

        await new OnCampaignBudgetExhaustedHandler(campaignProjection).HandleAsync(
            CreateContext(
                AdsEventTypes.CampaignBudgetExhausted,
                new CampaignBudgetExhaustedIntegrationEvent(
                    Guid.CreateVersion7(occurredAt),
                    occurredAt,
                    campaignId,
                    storeId,
                    new DateOnly(2026, 12, 25),
                    DailyLimitMinorUnits: 50_000,
                    CurrencyCode: "egp")),
            ct);

        await new OnPlacementExpiredHandler(placementProjection).HandleAsync(
            CreateContext(
                AdsEventTypes.PlacementExpired,
                new PlacementExpiredIntegrationEvent(
                    Guid.CreateVersion7(occurredAt),
                    occurredAt,
                    Guid.CreateVersion7(occurredAt),
                    Guid.CreateVersion7(occurredAt),
                    storeId)),
            ct);

        Assert.Equal(6, tx.ExecutedCommands.Count);
        Assert.All(tx.ExecutedCommands, cmd =>
        {
            Assert.Contains("reporting.", cmd.Sql, StringComparison.Ordinal);
            Assert.Contains("last_projected_at", cmd.Sql, StringComparison.Ordinal);
            Assert.Contains("ON CONFLICT", cmd.Sql, StringComparison.Ordinal);
            Assert.DoesNotContain("ads.", cmd.Sql, StringComparison.OrdinalIgnoreCase);
        });
        Assert.Equal(5, tx.ExecutedCommands.Count(c => c.Sql.Contains("reporting.daily_ad_campaign_metrics", StringComparison.Ordinal)));
        Assert.Single(tx.ExecutedCommands, c => c.Sql.Contains("reporting.daily_ad_placement_expiries", StringComparison.Ordinal));
    }

    [Fact]
    public void ReportingConsumers_RegistersAdsQueue_AndResolvesAllSixAdsEventTypes()
    {
        ServiceCollection services = new();
        services.AddReportingConsumers();
        IntegrationEventTypeRegistry registry = new IntegrationEventTypeRegistry()
            .RegisterReportingConsumedEvents();

        string[] expectedEvents =
        [
            AdsEventTypes.AdClickCharged,
            AdsEventTypes.InvalidClickDiscarded,
            AdsEventTypes.CampaignActivated,
            AdsEventTypes.CampaignPaused,
            AdsEventTypes.CampaignBudgetExhausted,
            AdsEventTypes.PlacementExpired,
        ];

        foreach (string eventType in expectedEvents)
        {
            Assert.True(registry.TryResolve(eventType, 1, out _), $"Expected registry to resolve {eventType}");
        }

        ConsumerQueueRegistration adsQueue = Assert.Single(
            services
                .Where(d => d.ServiceType == typeof(ConsumerQueueRegistration) && d.ImplementationInstance is ConsumerQueueRegistration)
                .Select(d => (ConsumerQueueRegistration)d.ImplementationInstance!),
            q => q.QueueName == ReportingConsumers.AdsQueueName);

        Assert.Equal("ads", adsQueue.PublisherModule);
        Assert.Equal(ConsumerTransactionMode.Dapper, adsQueue.TransactionMode);
        Assert.Equal("reporting", adsQueue.Schema);
        foreach (string eventType in expectedEvents)
        {
            Assert.Contains(eventType, adsQueue.RoutingKeys);
        }
    }

    [Fact]
    public void ReportingDbContext_ConfiguresAdsTablesInReportingSchemaWithTimestamptz()
    {
        DbContextOptions<ReportingDbContext> options = new DbContextOptionsBuilder<ReportingDbContext>()
            .UseNpgsql("Host=localhost;Database=orbit_reporting_ads_model_test")
            .Options;

        using ReportingDbContext dbContext = new(options, TimeProvider.System);
        IModel model = dbContext.Model;

        IEntityType? campaignMetrics = model.FindEntityType(typeof(DailyAdCampaignMetricsRecord));
        IEntityType? placementExpiries = model.FindEntityType(typeof(DailyAdPlacementExpiryRecord));

        Assert.NotNull(campaignMetrics);
        Assert.NotNull(placementExpiries);
        Assert.Equal("daily_ad_campaign_metrics", campaignMetrics.GetTableName());
        Assert.Equal("daily_ad_placement_expiries", placementExpiries.GetTableName());
        Assert.Equal("reporting", campaignMetrics.GetSchema());
        Assert.Equal("reporting", placementExpiries.GetSchema());
        Assert.Equal(
            ["MetricDate", "StoreId", "CampaignId"],
            campaignMetrics.FindPrimaryKey()!.Properties.Select(p => p.Name).ToArray());
        Assert.Equal(
            ["MetricDate", "StoreId"],
            placementExpiries.FindPrimaryKey()!.Properties.Select(p => p.Name).ToArray());

        foreach (IEntityType entityType in new[] { campaignMetrics, placementExpiries })
        {
            IProperty? lastProjectedAt = entityType.FindProperty("LastProjectedAt");
            Assert.NotNull(lastProjectedAt);
            Assert.Equal("timestamp with time zone", lastProjectedAt.GetColumnType());
        }
    }

    private static ConsumeContext<TEvent> CreateContext<TEvent>(string eventType, TEvent message)
        where TEvent : class
        => new(
            Message: message,
            EventId: Guid.CreateVersion7(),
            EventType: eventType,
            Version: 1,
            OccurredAt: new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero),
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

        public Task<int> ExecuteAsync(string sql, object? param = null, int? commandTimeout = null, CancellationToken cancellationToken = default)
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

    private sealed class StubConnectionFactory : IDbConnectionFactory
    {
        public ValueTask<DbConnection> OpenReadConnectionAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public ValueTask<DbConnection> OpenWriteConnectionAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
