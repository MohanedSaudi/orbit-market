using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.Modules.Ads.Domain.Auction;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Infrastructure.Jobs;

namespace Orbit.Modules.Ads.Domain.Tests.Auction;

public sealed class QualityScoreRefreshJobTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ExecuteAsync_RefreshesMultipleKeysetBatchesAndSkipsInvalidSignals()
    {
        FakeTimeProvider clock = new(BaseTime);
        CampaignId c1 = CampaignId.From(Guid.Parse("00000000-0000-7000-8000-000000000001"));
        CampaignId c2 = CampaignId.From(Guid.Parse("00000000-0000-7000-8000-000000000002"));
        CampaignId c3 = CampaignId.From(Guid.Parse("00000000-0000-7000-8000-000000000003"));
        CampaignId c4 = CampaignId.From(Guid.Parse("00000000-0000-7000-8000-000000000004"));

        InMemorySignalProvider provider = new(
        [
            new CampaignQualityInput(c1, Guid.CreateVersion7(), 1.0m, 1.0m, 1.0m, 1.0m),
            new CampaignQualityInput(c2, Guid.CreateVersion7(), 1.5m, 0.5m, 0.5m, 0.5m),
            new CampaignQualityInput(c3, Guid.CreateVersion7(), 0.5m, 0.5m, 0.5m, 0.5m),
            new CampaignQualityInput(c4, Guid.CreateVersion7(), 0.0m, 0.0m, 0.0m, 0.0m),
        ]);
        InMemoryQualityScoreStore store = new();

        using ServiceProvider serviceProvider = BuildServices(provider, store);
        QualityScoreRefreshOptions options = new() { BatchSize = 2, MaxBatchesPerRun = 10 };
        QualityScoreRefreshJob job = new(
            serviceProvider.GetRequiredService<IServiceScopeFactory>(),
            options,
            clock,
            NullLogger<QualityScoreRefreshJob>.Instance);

        QualityScoreRefreshJobResult result = await job.ExecuteAsync(TestContext.Current.CancellationToken);

        Assert.Equal(3, result.TotalRefreshed);
        Assert.Equal(1, result.TotalSkipped);
        Assert.Equal(2, result.BatchesExecuted);
        Assert.Equal(3, store.Saved.Count);
        Assert.Equal(1.0000m, store.Saved[0].Score.Value);
        Assert.Equal(0.5000m, store.Saved[1].Score.Value);
        Assert.Equal(QualityScore.MinValue, store.Saved[2].Score.Value);
        Assert.All(store.Saved, item => Assert.Equal(BaseTime, item.RefreshedAt));
    }

    [Fact]
    public async Task ExecuteAsync_RespectsMaxBatchesPerRunAndEmptySource()
    {
        FakeTimeProvider clock = new(BaseTime);
        InMemorySignalProvider emptyProvider = new([]);
        InMemoryQualityScoreStore emptyStore = new();
        using ServiceProvider emptySp = BuildServices(emptyProvider, emptyStore);
        QualityScoreRefreshJob emptyJob = new(
            emptySp.GetRequiredService<IServiceScopeFactory>(),
            new QualityScoreRefreshOptions { BatchSize = 2, MaxBatchesPerRun = 5 },
            clock,
            NullLogger<QualityScoreRefreshJob>.Instance);

        QualityScoreRefreshJobResult emptyResult = await emptyJob.ExecuteAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, emptyResult.TotalRefreshed);
        Assert.Equal(0, emptyResult.TotalSkipped);
        Assert.Equal(0, emptyResult.BatchesExecuted);

        CampaignQualityInput[] fiveInputs = Enumerable.Range(1, 5)
            .Select(i => new CampaignQualityInput(
                CampaignId.From(Guid.Parse($"00000000-0000-7000-8000-00000000000{i}")),
                Guid.CreateVersion7(),
                0.8m,
                0.8m,
                0.8m,
                0.8m))
            .ToArray();

        InMemorySignalProvider pagedProvider = new(fiveInputs);
        InMemoryQualityScoreStore pagedStore = new();
        using ServiceProvider pagedSp = BuildServices(pagedProvider, pagedStore);
        QualityScoreRefreshJob boundedJob = new(
            pagedSp.GetRequiredService<IServiceScopeFactory>(),
            new QualityScoreRefreshOptions { BatchSize = 2, MaxBatchesPerRun = 2 },
            clock,
            NullLogger<QualityScoreRefreshJob>.Instance);

        QualityScoreRefreshJobResult boundedResult = await boundedJob.ExecuteAsync(TestContext.Current.CancellationToken);
        Assert.Equal(4, boundedResult.TotalRefreshed);
        Assert.Equal(2, boundedResult.BatchesExecuted);
        Assert.Equal(4, pagedStore.Saved.Count);

        InMemorySignalProvider allInvalidProvider = new(
        [
            new CampaignQualityInput(
                CampaignId.From(Guid.Parse("00000000-0000-7000-8000-000000000009")),
                Guid.CreateVersion7(),
                -0.5m,
                0.5m,
                0.5m,
                0.5m),
        ]);
        InMemoryQualityScoreStore allInvalidStore = new();
        using ServiceProvider allInvalidSp = BuildServices(allInvalidProvider, allInvalidStore);
        QualityScoreRefreshJob allInvalidJob = new(
            allInvalidSp.GetRequiredService<IServiceScopeFactory>(),
            new QualityScoreRefreshOptions { BatchSize = 2, MaxBatchesPerRun = 2 },
            clock,
            NullLogger<QualityScoreRefreshJob>.Instance);

        QualityScoreRefreshJobResult allInvalidResult = await allInvalidJob.ExecuteAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, allInvalidResult.TotalRefreshed);
        Assert.Equal(1, allInvalidResult.TotalSkipped);
        Assert.Equal(1, allInvalidResult.BatchesExecuted);
        Assert.Empty(allInvalidStore.Saved);
    }

    [Fact]
    public async Task ExecuteAsync_WhenCancelled_ThrowsOperationCanceledException()
    {
        FakeTimeProvider clock = new(BaseTime);
        InMemorySignalProvider provider = new([]);
        InMemoryQualityScoreStore store = new();
        using ServiceProvider sp = BuildServices(provider, store);
        QualityScoreRefreshJob job = new(
            sp.GetRequiredService<IServiceScopeFactory>(),
            new QualityScoreRefreshOptions(),
            clock,
            NullLogger<QualityScoreRefreshJob>.Instance);

        using CancellationTokenSource cts = new();
        await cts.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => job.ExecuteAsync(cts.Token));
    }

    [Fact]
    public void OptionsValidate_RejectsInvalidValues()
    {
        new QualityScoreRefreshOptions().Validate();

        Assert.Throws<ArgumentOutOfRangeException>(() => new QualityScoreRefreshOptions { BatchSize = 0 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new QualityScoreRefreshOptions { BatchSize = 1001 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new QualityScoreRefreshOptions { MaxBatchesPerRun = 0 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new QualityScoreRefreshOptions { MaxBatchesPerRun = 1001 }.Validate());
        Assert.Throws<ArgumentException>(() => new QualityScoreRefreshOptions { CronExpression = " " }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new QualityScoreRefreshOptions
        {
            RelevanceWeight = 0.5m,
            RatingWeight = 0.5m,
            ConversionRateWeight = 0.5m,
            StockAvailabilityWeight = 0.5m,
        }.Validate());
    }

    private static ServiceProvider BuildServices(IQualityScoreSignalProvider provider, IQualityScoreStore store)
    {
        ServiceCollection services = new();
        services.AddSingleton(provider);
        services.AddSingleton(store);
        return services.BuildServiceProvider();
    }

    private sealed class InMemorySignalProvider(IReadOnlyList<CampaignQualityInput> items) : IQualityScoreSignalProvider
    {
        private readonly List<CampaignQualityInput> _ordered = [.. items.OrderBy(static x => x.CampaignId.Value)];

        public Task<IReadOnlyList<CampaignQualityInput>> GetBatchAsync(
            CampaignId? afterCampaignId,
            int batchSize,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IEnumerable<CampaignQualityInput> query = afterCampaignId is null
                ? _ordered
                : _ordered.Where(x => x.CampaignId.Value.CompareTo(afterCampaignId.Value) > 0);
            IReadOnlyList<CampaignQualityInput> batch = [.. query.Take(batchSize)];
            return Task.FromResult(batch);
        }
    }

    private sealed class InMemoryQualityScoreStore : IQualityScoreStore
    {
        public List<CampaignQualityScore> Saved { get; } = [];

        public Task SaveBatchAsync(IReadOnlyList<CampaignQualityScore> scores, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Saved.AddRange(scores);
            return Task.CompletedTask;
        }
    }
}
