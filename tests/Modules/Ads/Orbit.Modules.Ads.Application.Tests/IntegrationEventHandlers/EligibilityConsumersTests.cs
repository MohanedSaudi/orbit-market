using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.IntegrationEventHandlers;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Catalog.Contracts;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Ads.Application.Tests.IntegrationEventHandlers;

public sealed class EligibilityConsumersTests
{
    private static readonly DateTimeOffset BaseUtc = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task OnStockAdjusted_WhenAvailableAfterPositive_DoesNothing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(BaseUtc);
        Guid storeId = Guid.CreateVersion7();
        Guid productId = Guid.CreateVersion7();
        Guid variantId = Guid.CreateVersion7();
        Campaign active = CreateActiveCampaign(storeId, productId, timeProvider);
        InMemoryCampaignRepository repo = new([active]);
        FakeCatalogApi catalogApi = new(variantId, productId, storeId);
        OnStockAdjustedPauseCampaignsHandler handler = new(repo, catalogApi, timeProvider, NullLogger<OnStockAdjustedPauseCampaignsHandler>.Instance);

        StockAdjustedIntegrationEvent evt = new(Guid.CreateVersion7(), BaseUtc, Guid.CreateVersion7(), storeId, variantId, 5, 10, 10, "restock");
        await handler.HandleAsync(CreateContext(evt, InventoryEventTypes.StockAdjusted), ct);

        Assert.Equal(CampaignStatus.Active, active.Status);
        Assert.Equal(0, catalogApi.GetVariantCallCount);
    }

    [Fact]
    public async Task OnStockAdjusted_WhenOutOfStock_PausesMatchingActiveCampaignsOnly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(BaseUtc);
        Guid storeId = Guid.CreateVersion7();
        Guid productId = Guid.CreateVersion7();
        Guid otherProductId = Guid.CreateVersion7();
        Guid variantId = Guid.CreateVersion7();

        Campaign matching = CreateActiveCampaign(storeId, productId, timeProvider);
        Campaign unrelated = CreateActiveCampaign(storeId, otherProductId, timeProvider);
        Campaign alreadyPaused = CreateActiveCampaign(storeId, productId, timeProvider);
        Assert.True(alreadyPaused.Pause("manual", timeProvider).IsSuccess);

        InMemoryCampaignRepository repo = new([matching, unrelated, alreadyPaused]);
        FakeCatalogApi catalogApi = new(variantId, productId, storeId);
        OnStockAdjustedPauseCampaignsHandler handler = new(repo, catalogApi, timeProvider, NullLogger<OnStockAdjustedPauseCampaignsHandler>.Instance);

        StockAdjustedIntegrationEvent evt = new(Guid.CreateVersion7(), BaseUtc, Guid.CreateVersion7(), storeId, variantId, -3, 0, 0, "sold_out");
        await handler.HandleAsync(CreateContext(evt, InventoryEventTypes.StockAdjusted), ct);

        Assert.Equal(CampaignStatus.Paused, matching.Status);
        Assert.Equal("Out of stock", matching.PauseReason);
        Assert.Equal(CampaignStatus.Active, unrelated.Status);
        Assert.Equal(CampaignStatus.Paused, alreadyPaused.Status);
        Assert.Equal("manual", alreadyPaused.PauseReason);
    }

    [Fact]
    public async Task OnStockAdjusted_WhenVariantMissing_ReturnsWithoutPausing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(BaseUtc);
        Guid storeId = Guid.CreateVersion7();
        Guid productId = Guid.CreateVersion7();
        Campaign matching = CreateActiveCampaign(storeId, productId, timeProvider);
        InMemoryCampaignRepository repo = new([matching]);
        FakeCatalogApi catalogApi = new(Guid.CreateVersion7(), productId, storeId);
        OnStockAdjustedPauseCampaignsHandler handler = new(repo, catalogApi, timeProvider, NullLogger<OnStockAdjustedPauseCampaignsHandler>.Instance);

        StockAdjustedIntegrationEvent evt = new(Guid.CreateVersion7(), BaseUtc, Guid.CreateVersion7(), storeId, Guid.CreateVersion7(), -1, 0, 0, "sold_out");
        await handler.HandleAsync(CreateContext(evt, InventoryEventTypes.StockAdjusted), ct);

        Assert.Equal(CampaignStatus.Active, matching.Status);
    }

    [Fact]
    public async Task OnStockAdjusted_WhenEmptyIds_ThrowsNonRetryableException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(BaseUtc);
        OnStockAdjustedPauseCampaignsHandler handler = new(
            new InMemoryCampaignRepository([]),
            new FakeCatalogApi(Guid.Empty, Guid.Empty, Guid.Empty),
            timeProvider,
            NullLogger<OnStockAdjustedPauseCampaignsHandler>.Instance);

        StockAdjustedIntegrationEvent evt = new(Guid.CreateVersion7(), BaseUtc, Guid.CreateVersion7(), Guid.Empty, Guid.CreateVersion7(), -1, 0, 0, "sold_out");
        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            handler.HandleAsync(CreateContext(evt, InventoryEventTypes.StockAdjusted), ct));
    }

    [Fact]
    public async Task OnProductUnpublished_PausesMatchingActiveAndBudgetExhaustedCampaigns()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(BaseUtc);
        Guid storeId = Guid.CreateVersion7();
        Guid otherStoreId = Guid.CreateVersion7();
        Guid productId = Guid.CreateVersion7();
        Guid otherProductId = Guid.CreateVersion7();

        Campaign activeMatch = CreateActiveCampaign(storeId, productId, timeProvider);
        Campaign exhaustedMatch = CreateActiveCampaign(storeId, productId, timeProvider, dailyBudgetMinor: 1000, bidMinor: 1000);
        Assert.True(exhaustedMatch.RecordClickSpend(Money.FromMinorUnits(1000, Currency.Egp).Value, timeProvider).IsSuccess);
        Assert.Equal(CampaignStatus.BudgetExhausted, exhaustedMatch.Status);
        Campaign otherProduct = CreateActiveCampaign(storeId, otherProductId, timeProvider);
        Campaign otherStore = CreateActiveCampaign(otherStoreId, productId, timeProvider);

        InMemoryCampaignRepository repo = new([activeMatch, exhaustedMatch, otherProduct, otherStore]);
        OnProductUnpublishedPauseCampaignsHandler handler = new(repo, timeProvider, NullLogger<OnProductUnpublishedPauseCampaignsHandler>.Instance);

        ProductUnpublishedIntegrationEvent evt = new(Guid.CreateVersion7(), BaseUtc, productId, storeId, "policy", [Guid.CreateVersion7()]);
        await handler.HandleAsync(CreateContext(evt, CatalogEventTypes.ProductUnpublished), ct);

        Assert.Equal(CampaignStatus.Paused, activeMatch.Status);
        Assert.Equal("Product unpublished", activeMatch.PauseReason);
        Assert.Equal(CampaignStatus.Paused, exhaustedMatch.Status);
        Assert.Equal(CampaignStatus.Active, otherProduct.Status);
        Assert.Equal(CampaignStatus.Active, otherStore.Status);
    }

    [Fact]
    public async Task OnVendorSuspended_PausesAllActiveAndBudgetExhaustedCampaignsForStoreOnly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(BaseUtc);
        Guid suspendedStoreId = Guid.CreateVersion7();
        Guid healthyStoreId = Guid.CreateVersion7();
        Guid productId = Guid.CreateVersion7();

        Campaign suspendedA = CreateActiveCampaign(suspendedStoreId, productId, timeProvider);
        Campaign suspendedB = CreateActiveCampaign(suspendedStoreId, Guid.CreateVersion7(), timeProvider);
        Campaign healthy = CreateActiveCampaign(healthyStoreId, productId, timeProvider);

        InMemoryCampaignRepository repo = new([suspendedA, suspendedB, healthy]);
        OnVendorSuspendedPauseCampaignsHandler handler = new(repo, timeProvider, NullLogger<OnVendorSuspendedPauseCampaignsHandler>.Instance);

        VendorSuspendedIntegrationEvent evt = new(Guid.CreateVersion7(), BaseUtc, suspendedStoreId, "fraud");
        await handler.HandleAsync(CreateContext(evt, VendorEventTypes.VendorSuspended), ct);

        Assert.Equal(CampaignStatus.Paused, suspendedA.Status);
        Assert.Equal("Vendor suspended", suspendedA.PauseReason);
        Assert.Equal(CampaignStatus.Paused, suspendedB.Status);
        Assert.Equal(CampaignStatus.Active, healthy.Status);
    }

    [Fact]
    public async Task OnVendorSuspended_WhenEmptyStoreId_ThrowsNonRetryableException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        OnVendorSuspendedPauseCampaignsHandler handler = new(
            new InMemoryCampaignRepository([]),
            new FakeTimeProvider(BaseUtc),
            NullLogger<OnVendorSuspendedPauseCampaignsHandler>.Instance);

        VendorSuspendedIntegrationEvent evt = new(Guid.CreateVersion7(), BaseUtc, Guid.Empty, "fraud");
        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            handler.HandleAsync(CreateContext(evt, VendorEventTypes.VendorSuspended), ct));
    }

    private static Campaign CreateActiveCampaign(
        Guid storeId,
        Guid productId,
        TimeProvider timeProvider,
        long dailyBudgetMinor = 10_000,
        long bidMinor = 500)
    {
        Bid bid = Bid.Create(Money.FromMinorUnits(bidMinor, Currency.Egp).Value).Value;
        DailyBudget budget = DailyBudget.Create(
            Money.FromMinorUnits(dailyBudgetMinor, Currency.Egp).Value,
            DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime)).Value;
        TargetingRule targeting = TargetingRule.Create([productId], [], []).Value;
        Campaign campaign = Campaign.Create(storeId, "Test Campaign", bid, budget, targeting, null, timeProvider).Value;
        Assert.True(campaign.Activate(timeProvider).IsSuccess);
        return campaign;
    }

    private static ConsumeContext<TMessage> CreateContext<TMessage>(TMessage message, string eventType)
        where TMessage : class =>
        new(
            Message: message,
            EventId: Guid.CreateVersion7(),
            EventType: eventType,
            Version: 1,
            OccurredAt: BaseUtc,
            AggregateId: Guid.CreateVersion7().ToString("D"),
            AggregateVersion: 1,
            CorrelationId: Guid.CreateVersion7().ToString("D"),
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);

    private sealed class InMemoryCampaignRepository(IEnumerable<Campaign> campaigns) : ICampaignRepository
    {
        private readonly List<Campaign> _campaigns = [.. campaigns];

        public Task<Campaign?> GetByIdAsync(CampaignId id, CancellationToken cancellationToken) =>
            Task.FromResult(_campaigns.FirstOrDefault(c => c.Id == id));

        public Task<IReadOnlyList<Campaign>> GetActiveByStoreIdAsync(Guid storeId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Campaign>>(
                [.. _campaigns.Where(c => c.StoreId == storeId && c.Status is CampaignStatus.Active or CampaignStatus.BudgetExhausted)]);

        public Task<IReadOnlyList<Campaign>> GetActiveTargetingProductAsync(
            Guid storeId,
            Guid productId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Campaign>>(
                [.. _campaigns.Where(c =>
                    c.StoreId == storeId
                    && c.Status is CampaignStatus.Active or CampaignStatus.BudgetExhausted
                    && c.Targeting.ProductIds.Contains(productId))]);

        public Task AddAsync(Campaign campaign, CancellationToken cancellationToken)
        {
            _campaigns.Add(campaign);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeCatalogApi(Guid variantId, Guid productId, Guid storeId) : ICatalogApi
    {
        public int GetVariantCallCount { get; private set; }

        public Task<ProductSummaryDto?> GetProductAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<ProductSummaryDto?>(null);

        public Task<VariantSummaryDto?> GetVariantAsync(Guid id, CancellationToken cancellationToken)
        {
            GetVariantCallCount++;
            if (id != variantId || variantId == Guid.Empty)
            {
                return Task.FromResult<VariantSummaryDto?>(null);
            }

            return Task.FromResult<VariantSummaryDto?>(new VariantSummaryDto(
                variantId,
                productId,
                storeId,
                "SKU-1",
                new LocalizedTextDto("متغير", "Variant"),
                new Dictionary<string, string>(),
                IsActive: true));
        }

        public Task<IReadOnlyList<VariantSummaryDto>> GetVariantsByIdsAsync(
            IReadOnlyCollection<Guid> variantIds,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<VariantSummaryDto>>([]);

        public Task<CategoryDto?> GetCategoryAsync(Guid categoryId, CancellationToken cancellationToken) =>
            Task.FromResult<CategoryDto?>(null);
    }
}
