using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Reporting.Consumers;
using Orbit.Modules.Reporting.Persistence;
using Orbit.Modules.Reporting.Projections;
using Orbit.Modules.Reporting.RebuildProjection;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;

namespace Orbit.Modules.Reporting.Tests;

public sealed class ReportingProjectionRebuilderR2Tests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData("daily_ad_campaign_metrics")]
    [InlineData("daily_ad_placement_expiries")]
    [InlineData("daily_promo_redemptions")]
    [InlineData("daily_review_summaries")]
    [InlineData("all")]
    public void Targets_AcceptAllR2ProjectionsAndAll(string target)
    {
        Assert.True(ReportingProjectionTargets.TryNormalize(target, out string normalized));
        IReadOnlyList<string> resolved = ReportingProjectionTargets.ResolveProjections(normalized);
        if (target == "all")
        {
            Assert.Contains("daily_ad_campaign_metrics", resolved);
            Assert.Contains("daily_ad_placement_expiries", resolved);
            Assert.Contains("daily_promo_redemptions", resolved);
            Assert.Contains("daily_review_summaries", resolved);
        }
        else
        {
            Assert.Single(resolved, target);
        }
    }

    [Fact]
    public async Task DailyVendorSalesProjection_AppliesLineCancelledAndReturnCompletedDeltas()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        RecordingTxAccessor tx = new([]);
        DailyVendorSalesProjection projection = new(tx, new StubConnectionFactory(), clock);
        Guid storeId = Guid.CreateVersion7();

        OnLineCancelledHandler lineHandler = new(projection);
        await lineHandler.HandleAsync(
            CreateContext(OrderingEventTypes.LineCancelled, new LineCancelledIntegrationEvent(
                Guid.CreateVersion7(), BaseTime, Guid.CreateVersion7(), Guid.CreateVersion7(),
                Guid.CreateVersion7(), storeId, Guid.CreateVersion7(), 2, 4_500, "EGP", "Out of stock")),
            ct);

        OnReturnCompletedHandler returnHandler = new(projection);
        await returnHandler.HandleAsync(
            CreateContext(OrderingEventTypes.ReturnCompleted, new ReturnCompletedIntegrationEvent(
                Guid.CreateVersion7(), BaseTime, Guid.CreateVersion7(), Guid.CreateVersion7(),
                Guid.CreateVersion7(), Guid.CreateVersion7(), storeId, "Defective", 12_000, "EGP", "Refunded")),
            ct);

        Assert.Equal(2, tx.ExecutedCommands.Count);
        Assert.All(tx.ExecutedCommands, c => Assert.Contains("reporting.daily_vendor_sales", c.Sql, StringComparison.Ordinal));
    }

    [Fact]
    public async Task RebuildCore_All_ReplaysR1AndR2InboxEventsIdenticallyToLiveConsumers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = Guid.CreateVersion7();
        Guid campaignId = Guid.CreateVersion7();

        List<ReportingProjectionRebuilder.InboxReplayRow> inbox =
        [
            Row(OrderingEventTypes.LineCancelled, new LineCancelledIntegrationEvent(
                Guid.CreateVersion7(), BaseTime, Guid.CreateVersion7(), Guid.CreateVersion7(),
                Guid.CreateVersion7(), storeId, Guid.CreateVersion7(), 1, 3_000, "EGP", "OOS")),
            Row(OrderingEventTypes.ReturnCompleted, new ReturnCompletedIntegrationEvent(
                Guid.CreateVersion7(), BaseTime, Guid.CreateVersion7(), Guid.CreateVersion7(),
                Guid.CreateVersion7(), Guid.CreateVersion7(), storeId, "Defective", 8_000, "EGP", null)),
            Row(AdsEventTypes.AdClickCharged, new AdClickChargedIntegrationEvent(
                Guid.CreateVersion7(), BaseTime, Guid.CreateVersion7(), Guid.CreateVersion7(), campaignId, storeId, Guid.CreateVersion7(), 1, 250, "EGP")),
            Row(AdsEventTypes.PlacementExpired, new PlacementExpiredIntegrationEvent(
                Guid.CreateVersion7(), BaseTime, Guid.CreateVersion7(), Guid.CreateVersion7(), storeId)),
            Row(PricingEventTypes.CouponRedeemed, new CouponRedeemedIntegrationEvent(
                Guid.CreateVersion7(), BaseTime, Guid.CreateVersion7(), Guid.CreateVersion7(), storeId, "SAVE10", Guid.CreateVersion7(), Guid.CreateVersion7(), 1_500, "EGP")),
            Row(ReviewEventTypes.ReviewPublished, new ReviewPublishedIntegrationEvent(
                Guid.CreateVersion7(), BaseTime, Guid.CreateVersion7(), Guid.CreateVersion7(), storeId, 5)),
        ];

        RecordingTxAccessor tx = new(inbox);
        DbContextOptions<ReportingDbContext> dbOptions = new DbContextOptionsBuilder<ReportingDbContext>().Options;
        await using ReportingDbContext dbContext = new(dbOptions, clock);
        ReportingProjectionRebuilder rebuilder = new(dbContext, new StubConnectionFactory(), clock);

        HashSet<string> allTargets = new(ReportingProjectionTargets.IndividualProjections, StringComparer.Ordinal);
        int replayed = await rebuilder.ExecuteReplayCoreAsync(tx, allTargets, ct);

        Assert.Equal(inbox.Count, replayed);
        Assert.Contains(tx.ExecutedCommands, c => c.Sql.Contains("DELETE FROM reporting.daily_ad_campaign_metrics", StringComparison.Ordinal));
        Assert.Contains(tx.ExecutedCommands, c => c.Sql.Contains("DELETE FROM reporting.daily_ad_placement_expiries", StringComparison.Ordinal));
        Assert.Contains(tx.ExecutedCommands, c => c.Sql.Contains("DELETE FROM reporting.daily_promo_redemptions", StringComparison.Ordinal));
        Assert.Contains(tx.ExecutedCommands, c => c.Sql.Contains("DELETE FROM reporting.daily_review_summaries", StringComparison.Ordinal));
        Assert.Contains(tx.ExecutedCommands, c => c.Sql.Contains("INSERT INTO reporting.daily_ad_campaign_metrics", StringComparison.Ordinal));
        Assert.Contains(tx.ExecutedCommands, c => c.Sql.Contains("INSERT INTO reporting.daily_ad_placement_expiries", StringComparison.Ordinal));
        Assert.Contains(tx.ExecutedCommands, c => c.Sql.Contains("INSERT INTO reporting.daily_promo_redemptions", StringComparison.Ordinal));
        Assert.Contains(tx.ExecutedCommands, c => c.Sql.Contains("INSERT INTO reporting.daily_review_summaries", StringComparison.Ordinal));
        Assert.Equal(2, tx.ExecutedCommands.Count(c => c.Sql.Contains("INSERT INTO reporting.daily_vendor_sales", StringComparison.Ordinal)));
    }

    private static ReportingProjectionRebuilder.InboxReplayRow Row<T>(string type, T payload) =>
        new() { Type = type, Payload = JsonSerializer.Serialize(payload, WebJson) };

    private static ConsumeContext<T> CreateContext<T>(string eventType, T payload) where T : class =>
        new(payload, Guid.CreateVersion7(), eventType, 1, BaseTime, Guid.CreateVersion7().ToString("D"), 1, null, null, null, 1, 0);

    private sealed class RecordingTxAccessor(IReadOnlyList<ReportingProjectionRebuilder.InboxReplayRow> rows) : IConsumerTransactionAccessor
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
            => Task.FromResult(rows.Cast<T>());

        public Task<T> QuerySingleAsync<T>(string sql, object? param = null, int? commandTimeout = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<T?> QuerySingleOrDefaultAsync<T>(string sql, object? param = null, int? commandTimeout = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, int? commandTimeout = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubConnectionFactory : IDbConnectionFactory
    {
        public ValueTask<System.Data.Common.DbConnection> OpenReadConnectionAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<System.Data.Common.DbConnection> OpenWriteConnectionAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
