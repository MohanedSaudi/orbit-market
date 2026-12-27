using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Clicks;
using Orbit.Modules.Ads.Domain.Auction;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Domain.Clicks;
using Orbit.Modules.Ads.Infrastructure.Fraud;

namespace Orbit.Modules.Ads.Application.Tests.Clicks;

public sealed class ClickFraudFilterTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 6, 15, 10, 0, 0, TimeSpan.Zero);

    private static ClickTokenPayload SamplePayload(FakeTimeProvider clock, CampaignId? campaignId = null, Guid? productId = null) =>
        new(
            Guid.CreateVersion7(clock.GetUtcNow()),
            campaignId ?? CampaignId.New(clock),
            Guid.CreateVersion7(clock.GetUtcNow()),
            productId ?? Guid.CreateVersion7(clock.GetUtcNow()),
            1,
            Money.FromMinorUnits(150L, Currency.Egp).Value,
            clock.GetUtcNow().AddSeconds(-5),
            clock.GetUtcNow().AddMinutes(10));

    [Theory]
    [InlineData("Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)", true)]
    [InlineData("Mozilla/5.0 HeadlessChrome/124.0.0.0 Safari/537.36", true)]
    [InlineData("curl/8.4.0", true)]
    [InlineData("python-requests/2.31.0", true)]
    [InlineData("Playwright/1.44", true)]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/126.0.0.0 Safari/537.36", false)]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 17_5 like Mac OS X) AppleWebKit/605.1.15 Mobile/15E148 Safari/604.1", false)]
    public void BotSignatureStore_ClassifiesBotsAndBrowsers(string userAgent, bool expectedIsBot)
    {
        BotSignatureStore store = new();

        bool isBot = store.IsBot(userAgent, out string? matched);

        Assert.Equal(expectedIsBot, isBot);
        if (expectedIsBot)
        {
            Assert.False(string.IsNullOrWhiteSpace(matched));
        }
        else
        {
            Assert.Null(matched);
        }
    }

    [Fact]
    public async Task ClickFraudFilter_BotShortCircuitsDedupStore()
    {
        FakeTimeProvider clock = new(BaseTime);
        InMemoryClickDedupStore dedupStore = new();
        ClickFraudFilter filter = new(new BotSignatureStore(), new ClickDeduplicationPolicy(), dedupStore);
        ClickTokenPayload payload = SamplePayload(clock);

        ClickFraudDecision decision = await filter.EvaluateAsync(
            payload,
            "sess-1",
            "Scrapy/2.11",
            BaseTime,
            TestContext.Current.CancellationToken);

        Assert.False(decision.IsValid);
        Assert.Equal(ClickValidity.Bot, decision.Validity);
        Assert.Equal(0, dedupStore.ClaimAttempts);
    }

    [Fact]
    public async Task ClickFraudFilter_SameSessionWithinWindowIsDuplicate_AfterWindowIsValidAgain()
    {
        FakeTimeProvider clock = new(BaseTime);
        InMemoryClickDedupStore dedupStore = new();
        ClickDeduplicationPolicy policy = new(TimeSpan.FromMinutes(15));
        ClickFraudFilter filter = new(new BotSignatureStore(), policy, dedupStore);
        ClickTokenPayload payload = SamplePayload(clock);
        ClickTokenPayload payload2 = SamplePayload(clock, payload.CampaignId, payload.ProductId);
        ClickTokenPayload payload3 = SamplePayload(clock, payload.CampaignId, payload.ProductId);

        ClickFraudDecision first = await filter.EvaluateAsync(
            payload,
            "sess-A",
            "Mozilla/5.0 Chrome/126.0",
            BaseTime,
            TestContext.Current.CancellationToken);

        ClickFraudDecision secondWithinWindow = await filter.EvaluateAsync(
            payload,
            "sess-A",
            "Mozilla/5.0 Chrome/126.0",
            BaseTime.AddMinutes(5),
            TestContext.Current.CancellationToken);

        ClickFraudDecision differentSession = await filter.EvaluateAsync(
            payload2,
            "sess-B",
            "Mozilla/5.0 Chrome/126.0",
            BaseTime.AddMinutes(5),
            TestContext.Current.CancellationToken);

        ClickFraudDecision afterWindow = await filter.EvaluateAsync(
            payload3,
            "sess-A",
            "Mozilla/5.0 Chrome/126.0",
            BaseTime.AddMinutes(16),
            TestContext.Current.CancellationToken);

        Assert.True(first.IsValid);
        Assert.False(secondWithinWindow.IsValid);
        Assert.Equal(ClickValidity.DuplicateSession, secondWithinWindow.Validity);
        Assert.True(differentSession.IsValid);
        Assert.True(afterWindow.IsValid);
    }

    private sealed class InMemoryClickDedupStore : IClickDedupStore
    {
        private readonly Dictionary<string, DateTimeOffset> _entries = new(StringComparer.Ordinal);

        public int ClaimAttempts { get; private set; }

        public Task<bool> TryClaimWindowAsync(
            string dedupKey,
            DateTimeOffset now,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken)
        {
            ClaimAttempts++;
            if (_entries.TryGetValue(dedupKey, out DateTimeOffset existingExpiry) && existingExpiry > now)
            {
                return Task.FromResult(false);
            }

            _entries[dedupKey] = expiresAt;
            return Task.FromResult(true);
        }
    }
}
