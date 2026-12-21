using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Contracts;
using Orbit.Modules.Ads.Contracts.Dtos;
using Orbit.Modules.Catalog.Application.Products.SearchListings;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Catalog.Infrastructure.Gateways;

namespace Orbit.Modules.Catalog.Application.Tests.Gateways;

public sealed class AdsGatewayTests
{
    private static readonly DateTimeOffset BaseUtc = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task GetSponsoredContentAsync_CapsSlotsAtMaxPerPage_AndLabelsSponsored()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        MutableTimeProvider timeProvider = new(BaseUtc);
        FakeAdsApi fakeAds = new();
        for (int i = 1; i <= 5; i++)
        {
            fakeAds.Slots.Add(new SponsoredSlotDto(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                i,
                $"tok-{i}",
                BaseUtc.AddMinutes(10)));
        }

        CatalogAdsGatewayOptions options = new() { MaxSponsoredSlotsPerPage = 3 };
        AdsGatewayResiliencePolicy resiliencePolicy = new(options, timeProvider);
        AdsGateway gateway = new(options, resiliencePolicy, timeProvider, NullLogger<AdsGateway>.Instance, fakeAds);

        SponsoredPlacementResult result = await gateway.GetSponsoredContentAsync("phone", null, null, 10, ct);

        Assert.False(result.Degraded);
        Assert.Equal(3, result.Slots.Count);
        Assert.All(result.Slots, slot => Assert.True(slot.IsSponsored));
        Assert.Equal(3, fakeAds.LastSlotsRequest?.MaxSlots);
    }

    [Fact]
    public async Task GetSponsoredContentAsync_FiltersActiveBannersByScheduleWindow_AndLabelsSponsored()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        MutableTimeProvider timeProvider = new(BaseUtc);
        FakeAdsApi fakeAds = new();
        Guid slotId = Guid.CreateVersion7();
        Guid activeBookingId = Guid.CreateVersion7();
        fakeAds.Placements.AddRange([
            new PlacementBookingDto(activeBookingId, slotId, Guid.CreateVersion7(), BaseUtc.AddHours(-1), BaseUtc.AddHours(1), 5000, "EGP", "https://cdn/active.webp", "Active"),
            new PlacementBookingDto(Guid.CreateVersion7(), slotId, Guid.CreateVersion7(), BaseUtc.AddHours(1), BaseUtc.AddHours(2), 5000, "EGP", "https://cdn/future.webp", "Active"),
            new PlacementBookingDto(Guid.CreateVersion7(), slotId, Guid.CreateVersion7(), BaseUtc.AddHours(-2), BaseUtc, 5000, "EGP", "https://cdn/expired.webp", "Active"),
            new PlacementBookingDto(Guid.CreateVersion7(), slotId, Guid.CreateVersion7(), BaseUtc.AddHours(-1), BaseUtc.AddHours(1), 5000, "EGP", "https://cdn/cancelled.webp", "Cancelled"),
        ]);

        CatalogAdsGatewayOptions options = new() { MaxSponsoredSlotsPerPage = 3 };
        AdsGateway gateway = new(options, new AdsGatewayResiliencePolicy(options, timeProvider), timeProvider, NullLogger<AdsGateway>.Instance, fakeAds);

        SponsoredPlacementResult result = await gateway.GetSponsoredContentAsync("laptop", null, "search-top", 3, ct);

        Assert.False(result.Degraded);
        Assert.Single(result.Banners);
        Assert.Equal(activeBookingId, result.Banners[0].BookingId);
        Assert.True(result.Banners[0].IsSponsored);
    }

    [Fact]
    public async Task GetSponsoredContentAsync_WhenAdsApiTimesOut_DegradesGracefully()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        MutableTimeProvider timeProvider = new(BaseUtc);
        FakeAdsApi fakeAds = new() { Delay = TimeSpan.FromMilliseconds(400) };

        CatalogAdsGatewayOptions options = new()
        {
            Timeout = TimeSpan.FromMilliseconds(50),
            MaxSponsoredSlotsPerPage = 3,
        };
        AdsGateway gateway = new(options, new AdsGatewayResiliencePolicy(options, timeProvider), timeProvider, NullLogger<AdsGateway>.Instance, fakeAds);

        SponsoredPlacementResult result = await gateway.GetSponsoredContentAsync("phone", null, null, 3, ct);

        Assert.True(result.Degraded);
        Assert.Empty(result.Slots);
        Assert.Empty(result.Banners);
    }

    [Fact]
    public async Task GetSponsoredContentAsync_CircuitBreakerOpensAfterThreshold_AndResetsAfterBreakDuration()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        MutableTimeProvider timeProvider = new(BaseUtc);
        FakeAdsApi fakeAds = new() { ThrowException = new TimeoutException("Ads unreachable") };

        CatalogAdsGatewayOptions options = new()
        {
            CircuitBreakerFailureThreshold = 2,
            CircuitBreakerBreakDuration = TimeSpan.FromSeconds(30),
            MaxSponsoredSlotsPerPage = 3,
        };
        AdsGatewayResiliencePolicy resiliencePolicy = new(options, timeProvider);
        AdsGateway gateway = new(options, resiliencePolicy, timeProvider, NullLogger<AdsGateway>.Instance, fakeAds);

        SponsoredPlacementResult first = await gateway.GetSponsoredContentAsync("phone", null, null, 3, ct);
        SponsoredPlacementResult second = await gateway.GetSponsoredContentAsync("phone", null, null, 3, ct);
        SponsoredPlacementResult thirdWhileOpen = await gateway.GetSponsoredContentAsync("phone", null, null, 3, ct);

        Assert.True(first.Degraded);
        Assert.True(second.Degraded);
        Assert.True(thirdWhileOpen.Degraded);
        Assert.Equal(2, fakeAds.SlotsCallCount);

        fakeAds.ThrowException = null;
        fakeAds.Slots.Add(new SponsoredSlotDto(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            1,
            "recovered-token",
            BaseUtc.AddMinutes(5)));

        timeProvider.Advance(TimeSpan.FromSeconds(31));
        SponsoredPlacementResult afterCooldown = await gateway.GetSponsoredContentAsync("phone", null, null, 3, ct);

        Assert.False(afterCooldown.Degraded);
        Assert.Single(afterCooldown.Slots);
        Assert.True(afterCooldown.Slots[0].IsSponsored);
        Assert.Equal(3, fakeAds.SlotsCallCount);
    }

    [Fact]
    public async Task GetSponsoredContentAsync_WhenAdsApiIsNull_DegradesGracefully()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        MutableTimeProvider timeProvider = new(BaseUtc);
        CatalogAdsGatewayOptions options = new();
        AdsGateway gateway = new(options, new AdsGatewayResiliencePolicy(options, timeProvider), timeProvider, NullLogger<AdsGateway>.Instance, adsApi: null);

        SponsoredPlacementResult result = await gateway.GetSponsoredContentAsync("phone", null, "search-top", 3, ct);

        Assert.True(result.Degraded);
        Assert.Empty(result.Slots);
        Assert.Empty(result.Banners);
    }

    [Fact]
    public async Task SearchListingsQueryHandler_WhenAdsDegrades_ReturnsOrganicResults()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid productId = Guid.CreateVersion7();
        FakeSearchReadRepository readRepo = new(CreateSampleRow(productId));
        FakeSponsoredSlotsGateway adsGateway = new(new SponsoredPlacementResult([], [], Degraded: true));
        SearchListingsQueryHandler handler = new(readRepo, NullLogger<SearchListingsQueryHandler>.Instance, adsGateway);

        Result<SearchListingsResponse> result = await handler.HandleAsync(new SearchListingsQuery(Query: "phone", PageSize: 10), ct);

        Assert.True(result.IsSuccess);
        Assert.Single(result.Value.Items);
        Assert.Equal(productId, result.Value.Items[0].ProductId);
        Assert.NotNull(result.Value.SponsoredSlots);
        Assert.Empty(result.Value.SponsoredSlots);
        Assert.NotNull(result.Value.SponsoredBanners);
        Assert.Empty(result.Value.SponsoredBanners);
    }

    [Fact]
    public async Task SearchListingsQueryHandler_IncludesSponsoredSlotsAndBannersFromGateway()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid organicId = Guid.CreateVersion7();
        Guid sponsoredProductId = Guid.CreateVersion7();
        Guid bookingId = Guid.CreateVersion7();
        FakeSearchReadRepository readRepo = new(CreateSampleRow(organicId));
        SponsoredSlotItem slot = new(Guid.CreateVersion7(), Guid.CreateVersion7(), sponsoredProductId, 1, "tok-1", BaseUtc.AddMinutes(10));
        SponsoredBannerItem banner = new(bookingId, Guid.CreateVersion7(), Guid.CreateVersion7(), "https://cdn/banner.webp", BaseUtc.AddHours(-1), BaseUtc.AddHours(1));
        FakeSponsoredSlotsGateway adsGateway = new(new SponsoredPlacementResult([slot], [banner], Degraded: false));
        SearchListingsQueryHandler handler = new(readRepo, NullLogger<SearchListingsQueryHandler>.Instance, adsGateway);

        Result<SearchListingsResponse> result = await handler.HandleAsync(new SearchListingsQuery(Query: "phone", PageSize: 10), ct);

        Assert.True(result.IsSuccess);
        Assert.Single(result.Value.Items);
        Assert.Single(result.Value.SponsoredSlots!);
        Assert.True(result.Value.SponsoredSlots![0].IsSponsored);
        Assert.Single(result.Value.SponsoredBanners!);
        Assert.True(result.Value.SponsoredBanners![0].IsSponsored);
    }

    private static ListingSearchRow CreateSampleRow(Guid productId) => new(
        new ListingSummaryDto(
            productId,
            Guid.CreateVersion7(),
            "Cairo Tech",
            "كايرو تك",
            Guid.CreateVersion7(),
            new LocalizedTextDto("هاتف", "Phone"),
            "phone",
            "Orbit",
            100_000,
            "EGP",
            4.5m,
            10,
            "catalog/phone.webp",
            BaseUtc),
        RelevanceScore: 1000,
        PriceSortValue: 100_000);

    private sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private sealed class FakeAdsApi : IAdsApi
    {
        public List<SponsoredSlotDto> Slots { get; } = [];

        public List<PlacementBookingDto> Placements { get; } = [];

        public TimeSpan Delay { get; set; }

        public Exception? ThrowException { get; set; }

        public int SlotsCallCount { get; private set; }

        public SponsoredSlotsRequestDto? LastSlotsRequest { get; private set; }

        public Task<AdWalletDto?> GetAdWalletAsync(Guid storeId, CancellationToken cancellationToken) =>
            Task.FromResult<AdWalletDto?>(null);

        public async Task<IReadOnlyList<PlacementBookingDto>> GetActivePlacementsAsync(
            string slotCode,
            DateTimeOffset asOf,
            CancellationToken cancellationToken)
        {
            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, cancellationToken).ConfigureAwait(false);
            }

            if (ThrowException is not null)
            {
                throw ThrowException;
            }

            return [.. Placements];
        }

        public Task<CampaignDto?> GetCampaignAsync(Guid campaignId, CancellationToken cancellationToken) =>
            Task.FromResult<CampaignDto?>(null);

        public async Task<IReadOnlyList<SponsoredSlotDto>> GetSponsoredSlotsAsync(
            SponsoredSlotsRequestDto request,
            CancellationToken cancellationToken)
        {
            SlotsCallCount++;
            LastSlotsRequest = request;

            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, cancellationToken).ConfigureAwait(false);
            }

            if (ThrowException is not null)
            {
                throw ThrowException;
            }

            return [.. Slots];
        }
    }

    private sealed class FakeSearchReadRepository(params ListingSearchRow[] rows) : IListingSearchReadRepository
    {
        public Task<IReadOnlyList<ListingSearchRow>> SearchAsync(ListingSearchCriteria criteria, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ListingSearchRow>>(rows);
    }

    private sealed class FakeSponsoredSlotsGateway(SponsoredPlacementResult response) : IAdsSponsoredSlotsGateway
    {
        public Task<SponsoredPlacementResult> GetSponsoredContentAsync(
            string? query,
            Guid? categoryId,
            string? bannerSlotCode,
            int maxSlots,
            CancellationToken cancellationToken) =>
            Task.FromResult(response);
    }
}
