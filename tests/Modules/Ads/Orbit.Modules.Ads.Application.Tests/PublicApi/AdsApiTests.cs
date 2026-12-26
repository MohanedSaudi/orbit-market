using System.Security.Cryptography;

using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Application.PublicApi;
using Orbit.Modules.Ads.Contracts.Dtos;
using Orbit.Modules.Ads.Domain.Auction;

namespace Orbit.Modules.Ads.Application.Tests.PublicApi;

public sealed class AdsApiTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task GetSponsoredSlotsAsync_RanksEligibleCandidatesAndIssuesVerifiableClickTokens()
    {
        HmacClickTokenSigner signer = new(RandomNumberGenerator.GetBytes(32));
        FakeTimeProvider timeProvider = new(Now);
        Guid storeA = Guid.CreateVersion7();
        Guid storeB = Guid.CreateVersion7();
        Guid storeC = Guid.CreateVersion7();
        Guid lowCampaignId = Guid.CreateVersion7();
        Guid highCampaignId = Guid.CreateVersion7();
        Guid noProductCampaignId = Guid.CreateVersion7();
        Guid usdCampaignId = Guid.CreateVersion7();
        Guid productA = Guid.CreateVersion7();
        Guid productB = Guid.CreateVersion7();

        FakeAdsReadStore readStore = new()
        {
            AuctionCandidates =
            [
                new(lowCampaignId, storeA, 200, "EGP", [productA]),
                new(noProductCampaignId, storeC, 9999, "EGP", []),
                new(highCampaignId, storeB, 500, "EGP", [productB]),
                new(usdCampaignId, storeC, 800, "USD", [Guid.CreateVersion7()]),
            ],
        };

        AdsApi api = new(readStore, signer, timeProvider, NullLogger<AdsApi>.Instance);

        IReadOnlyList<SponsoredSlotDto> slots = await api.GetSponsoredSlotsAsync(
            new SponsoredSlotsRequestDto("shoes", null, MaxSlots: 2, AsOf: Now),
            CancellationToken.None);

        Assert.Equal(2, slots.Count);
        Assert.Equal(highCampaignId, slots[0].CampaignId);
        Assert.Equal(storeB, slots[0].StoreId);
        Assert.Equal(productB, slots[0].ProductId);
        Assert.Equal(1, slots[0].SlotPosition);
        Assert.Equal(Now.AddMinutes(15), slots[0].TokenExpiresAt);

        Assert.Equal(lowCampaignId, slots[1].CampaignId);
        Assert.Equal(2, slots[1].SlotPosition);

        Result<ClickTokenPayload> verifiedTop = signer.Verify(slots[0].ClickToken, Now.AddMinutes(1));
        Assert.True(verifiedTop.IsSuccess);
        Assert.Equal(highCampaignId, verifiedTop.Value.CampaignId.Value);
        Assert.Equal(201, verifiedTop.Value.ClickPrice.MinorUnits);
        Assert.Equal("EGP", verifiedTop.Value.ClickPrice.Currency.Code);
    }

    [Fact]
    public async Task GetSponsoredSlotsAsync_WhenMaxSlotsNonPositive_ReturnsEmptyWithoutQuerying()
    {
        FakeAdsReadStore readStore = new();
        HmacClickTokenSigner signer = new(RandomNumberGenerator.GetBytes(32));
        AdsApi api = new(readStore, signer, new FakeTimeProvider(Now), NullLogger<AdsApi>.Instance);

        IReadOnlyList<SponsoredSlotDto> slots = await api.GetSponsoredSlotsAsync(
            new SponsoredSlotsRequestDto("shoes", null, MaxSlots: 0, AsOf: Now),
            CancellationToken.None);

        Assert.Empty(slots);
        Assert.Equal(0, readStore.AuctionQueries);
    }

    [Fact]
    public async Task GetSponsoredSlotsAsync_WhenNoEligibleCandidates_ReturnsEmpty()
    {
        FakeAdsReadStore readStore = new();
        HmacClickTokenSigner signer = new(RandomNumberGenerator.GetBytes(32));
        AdsApi api = new(readStore, signer, new FakeTimeProvider(Now), NullLogger<AdsApi>.Instance);

        IReadOnlyList<SponsoredSlotDto> slots = await api.GetSponsoredSlotsAsync(
            new SponsoredSlotsRequestDto("unknown", null, MaxSlots: 3, AsOf: Now),
            CancellationToken.None);

        Assert.Empty(slots);
        Assert.Equal(1, readStore.AuctionQueries);
    }

    [Fact]
    public async Task GetActivePlacementsAsync_NormalizesSlotCodeAndSkipsBlank()
    {
        Guid bookingId = Guid.CreateVersion7();
        Guid slotId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        FakeAdsReadStore readStore = new()
        {
            ActivePlacements =
            [
                new(bookingId, slotId, storeId, Now.AddHours(-1), Now.AddHours(5), 5000, "EGP", "https://cdn.orbit.example/b.png", "Active"),
            ],
        };
        HmacClickTokenSigner signer = new(RandomNumberGenerator.GetBytes(32));
        AdsApi api = new(readStore, signer, new FakeTimeProvider(Now), NullLogger<AdsApi>.Instance);

        Assert.Empty(await api.GetActivePlacementsAsync("   ", Now, CancellationToken.None));

        IReadOnlyList<PlacementBookingDto> placements = await api.GetActivePlacementsAsync("  search-top  ", Now, CancellationToken.None);
        PlacementBookingDto single = Assert.Single(placements);
        Assert.Equal(bookingId, single.BookingId);
        Assert.Equal("search-top", readStore.LastSlotCode);
    }

    [Fact]
    public async Task GetAdWalletAndCampaignAsync_ReturnNullForEmptyIdsAndDelegateOtherwise()
    {
        Guid storeId = Guid.CreateVersion7();
        Guid campaignId = Guid.CreateVersion7();
        FakeAdsReadStore readStore = new()
        {
            Wallet = new(Guid.CreateVersion7(), storeId, 10_000, 1_000, "EGP", Now),
            Campaign = new(campaignId, storeId, "Launch", "Active", 300, 3_000, 0, "EGP", DateOnly.FromDateTime(Now.UtcDateTime), null, null),
        };
        HmacClickTokenSigner signer = new(RandomNumberGenerator.GetBytes(32));
        AdsApi api = new(readStore, signer, new FakeTimeProvider(Now), NullLogger<AdsApi>.Instance);

        Assert.Null(await api.GetAdWalletAsync(Guid.Empty, CancellationToken.None));
        Assert.Null(await api.GetCampaignAsync(Guid.Empty, CancellationToken.None));
        Assert.Equal(storeId, (await api.GetAdWalletAsync(storeId, CancellationToken.None))?.StoreId);
        Assert.Equal(campaignId, (await api.GetCampaignAsync(campaignId, CancellationToken.None))?.CampaignId);
    }
}
