using System.Security.Cryptography;

using Microsoft.Extensions.Logging.Abstractions;

using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Application.PublicApi;
using Orbit.Modules.Ads.Contracts.Dtos;
using Orbit.Modules.Ads.Domain.Auction;
using Orbit.Modules.Ads.Infrastructure.Persistence;

namespace Orbit.Modules.Ads.Application.Tests.Auction;

public sealed class AdsAuctionQualityScoreAndWildcardEscapeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void DapperAdsReadStore_EscapesLikeWildcardsAndSelectsPersistedQualityScore()
    {
        Assert.Equal(@"\%", DapperAdsReadStore.EscapeLikePattern("%"));
        Assert.Equal(@"\_", DapperAdsReadStore.EscapeLikePattern("_"));
        Assert.Equal(@"50\%\_\\off", DapperAdsReadStore.EscapeLikePattern(@"50%_\off"));

        string sql = DapperAdsReadStore.ActiveAuctionCandidatesSql;
        Assert.Contains("c.quality_score AS QualityScore", sql, StringComparison.Ordinal);
        Assert.Contains("@QueryLikePattern", sql, StringComparison.Ordinal);
        int escapeCount = sql.Split("ESCAPE '\\'", StringSplitOptions.None).Length - 1;
        Assert.Equal(2, escapeCount);
    }

    [Fact]
    public async Task GetSponsoredSlotsAsync_RanksUsingPersistedQualityScoreWithHalfFallback()
    {
        Guid highQualityCampaign = Guid.CreateVersion7(Now);
        Guid defaultQualityCampaign = Guid.CreateVersion7(Now);
        Guid lowQualityCampaign = Guid.CreateVersion7(Now);

        FakeAdsReadStore readStore = new()
        {
            AuctionCandidates =
            [
                new(lowQualityCampaign, Guid.CreateVersion7(Now), 400, "EGP", [Guid.CreateVersion7(Now)], QualityScore: 0.20m),
                new(defaultQualityCampaign, Guid.CreateVersion7(Now), 320, "EGP", [Guid.CreateVersion7(Now)], QualityScore: null),
                new(highQualityCampaign, Guid.CreateVersion7(Now), 300, "EGP", [Guid.CreateVersion7(Now)], QualityScore: 0.95m),
            ],
        };

        AdsApi api = new(readStore, new HmacClickTokenSigner(RandomNumberGenerator.GetBytes(32)), new FakeTimeProvider(Now), NullLogger<AdsApi>.Instance);

        IReadOnlyList<SponsoredSlotDto> slots = await api.GetSponsoredSlotsAsync(
            new SponsoredSlotsRequestDto("shoes", null, MaxSlots: 3, AsOf: Now),
            TestContext.Current.CancellationToken);

        Assert.Equal(3, slots.Count);
        Assert.Equal(highQualityCampaign, slots[0].CampaignId);
        Assert.Equal(defaultQualityCampaign, slots[1].CampaignId);
        Assert.Equal(lowQualityCampaign, slots[2].CampaignId);
    }
}
