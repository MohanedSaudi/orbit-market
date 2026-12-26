using System.Security.Cryptography;

using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Auction.GetSponsoredSlots;
using Orbit.Modules.Ads.Application.Campaigns.GetStoreCampaigns;
using Orbit.Modules.Ads.Application.Placements.GetActivePlacements;
using Orbit.Modules.Ads.Application.Placements.GetPlacementCalendar;
using Orbit.Modules.Ads.Application.Placements.GetPlacementSlots;
using Orbit.Modules.Ads.Application.PublicApi;
using Orbit.Modules.Ads.Application.Wallet.GetAdWalletOverview;
using Orbit.Modules.Ads.Contracts.Dtos;
using Orbit.Modules.Ads.Domain.Auction;
using Orbit.Modules.Ads.Domain.Wallet;

namespace Orbit.Modules.Ads.Application.Tests.Queries;

public sealed class AdsQueryUseCaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task GetSponsoredSlotsQuery_ReturnsSlotsFromAdsApiAndValidatesBounds()
    {
        Guid campaignId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid productId = Guid.CreateVersion7();
        FakeAdsReadStore readStore = new()
        {
            AuctionCandidates = [new(campaignId, storeId, 300, "EGP", [productId])],
        };
        AdsApi adsApi = new(readStore, new HmacClickTokenSigner(RandomNumberGenerator.GetBytes(32)), new FakeTimeProvider(Now), NullLogger<AdsApi>.Instance);
        GetSponsoredSlotsQueryHandler handler = new(adsApi, new FakeTimeProvider(Now));

        Result<IReadOnlyList<SponsoredSlotDto>> result = await handler.HandleAsync(
            new GetSponsoredSlotsQuery("phone", null, MaxSlots: 3),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Single(result.Value);
        Assert.Equal(campaignId, result.Value[0].CampaignId);

        GetSponsoredSlotsQueryValidator validator = new();
        Assert.False(validator.Validate(new GetSponsoredSlotsQuery(null, null, 0)).IsValid);
        Assert.False(validator.Validate(new GetSponsoredSlotsQuery(null, Guid.Empty, 3)).IsValid);
    }

    [Fact]
    public async Task GetActivePlacementsQuery_ReturnsPlacementsAndValidatesSlotCode()
    {
        FakeAdsReadStore readStore = new()
        {
            ActivePlacements =
            [
                new(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Now.AddHours(-1), Now.AddHours(2), 1000, "EGP", null, "Active"),
            ],
        };
        GetActivePlacementsQueryHandler handler = new(readStore, new FakeTimeProvider(Now));

        Result<IReadOnlyList<PlacementBookingDto>> result = await handler.HandleAsync(
            new GetActivePlacementsQuery("  HOMEPAGE_HERO  "),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Single(result.Value);
        Assert.Equal("HOMEPAGE_HERO", readStore.LastSlotCode);
        Assert.False(new GetActivePlacementsQueryValidator().Validate(new GetActivePlacementsQuery("")).IsValid);
    }

    [Fact]
    public async Task GetPlacementSlotsQuery_ReturnsSlots()
    {
        FakeAdsReadStore readStore = new()
        {
            PlacementSlots =
            [
                new(Guid.CreateVersion7(), "homepage_hero", "Homepage Hero", "بانر الرئيسية", 50_000, "EGP", 1, 30, true),
            ],
        };
        GetPlacementSlotsQueryHandler handler = new(readStore);

        Result<IReadOnlyList<PlacementSlotDto>> result = await handler.HandleAsync(
            new GetPlacementSlotsQuery(ActiveOnly: true),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Single(result.Value);
        Assert.True(readStore.LastActiveOnly);
    }

    [Fact]
    public async Task GetPlacementCalendarQuery_ReturnsBookingsAndValidatesRange()
    {
        Guid storeId = Guid.CreateVersion7();
        Guid slotId = Guid.CreateVersion7();
        FakeAdsReadStore readStore = new()
        {
            CalendarBookings =
            [
                new(Guid.CreateVersion7(), slotId, storeId, Now, Now.AddDays(3), 150_000, "EGP", null, "Booked"),
            ],
        };
        GetPlacementCalendarQueryHandler handler = new(readStore);

        Result<PlacementCalendarDto> result = await handler.HandleAsync(
            new GetPlacementCalendarQuery(storeId, slotId, Now, Now.AddDays(30)),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Single(result.Value.Bookings);

        GetPlacementCalendarQueryValidator validator = new();
        Assert.False(validator.Validate(new GetPlacementCalendarQuery(storeId, slotId, Now.AddDays(5), Now)).IsValid);
    }

    [Fact]
    public async Task GetAdWalletOverviewQuery_ReturnsWalletWithEntriesOrNotFound()
    {
        Guid storeId = Guid.CreateVersion7();
        Guid walletId = Guid.CreateVersion7();
        FakeAdsReadStore readStore = new();
        GetAdWalletOverviewQueryHandler handler = new(readStore);

        Result<AdWalletOverviewDto> missing = await handler.HandleAsync(
            new GetAdWalletOverviewQuery(storeId),
            CancellationToken.None);
        Assert.Equal(WalletErrors.NotFound, missing.Error);

        readStore.Wallet = new(walletId, storeId, 20_000, 2_000, "EGP", Now);
        readStore.WalletEntries =
        [
            new(Guid.CreateVersion7(), walletId, "Credit", "TopUp", 20_000, 20_000, "EGP", "topup:1", Now),
        ];

        Result<AdWalletOverviewDto> found = await handler.HandleAsync(
            new GetAdWalletOverviewQuery(storeId, EntryLimit: 10),
            CancellationToken.None);
        Assert.True(found.IsSuccess);
        Assert.Equal(walletId, found.Value.Wallet.WalletId);
        Assert.Single(found.Value.Entries);
        Assert.False(new GetAdWalletOverviewQueryValidator().Validate(new GetAdWalletOverviewQuery(storeId, EntryLimit: 500)).IsValid);
    }

    [Fact]
    public async Task GetStoreCampaignsQuery_ReturnsCampaignPerformanceAndValidatesStoreId()
    {
        Guid storeId = Guid.CreateVersion7();
        FakeAdsReadStore readStore = new()
        {
            StoreCampaigns =
            [
                new(Guid.CreateVersion7(), storeId, "Campaign A", "Active", 200, 2_000, 400, "EGP", DateOnly.FromDateTime(Now.UtcDateTime), null, null, 0, 2, 400, 0, 0),
            ],
        };
        GetStoreCampaignsQueryHandler handler = new(readStore);

        Result<IReadOnlyList<CampaignPerformanceDto>> result = await handler.HandleAsync(
            new GetStoreCampaignsQuery(storeId),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        CampaignPerformanceDto single = Assert.Single(result.Value);
        Assert.Equal(2, single.Clicks);
        Assert.Equal(400, single.SpendMinorUnits);
        Assert.False(new GetStoreCampaignsQueryValidator().Validate(new GetStoreCampaignsQuery(Guid.Empty)).IsValid);
    }
}
