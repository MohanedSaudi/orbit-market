using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Domain.Campaigns.Events;
using Orbit.Modules.Ads.Domain.Clicks;
using Orbit.Modules.Ads.Domain.Clicks.Events;
using Orbit.Modules.Ads.Domain.Placements;
using Orbit.Modules.Ads.Domain.Placements.Events;
using Orbit.Modules.Ads.Domain.Wallet;
using Orbit.Modules.Ads.Domain.Wallet.Events;
using Orbit.Modules.Ads.Infrastructure.Fraud;
using Orbit.Modules.Ads.Infrastructure.Persistence;

namespace Orbit.Modules.Ads.Domain.Tests.Persistence;

public sealed class AdsPersistenceModelTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AdsDbContext_ConfiguresAdsSchemaTablesAndXminConcurrency()
    {
        DbContextOptions<AdsDbContext> options = new DbContextOptionsBuilder<AdsDbContext>()
            .UseNpgsql("Host=localhost;Database=orbit_test;Username=orbit_ads")
            .Options;

        using AdsDbContext context = new(options, new FakeTimeProvider(BaseTime));
        IModel model = context.Model;

        Assert.Equal("ads", model.GetDefaultSchema());

        Type[] aggregateTypes =
        [
            typeof(AdWallet),
            typeof(PlacementSlot),
            typeof(PlacementBooking),
            typeof(Campaign),
            typeof(AdClick),
        ];

        foreach (Type aggregateType in aggregateTypes)
        {
            IEntityType? entityType = model.FindEntityType(aggregateType);
            Assert.NotNull(entityType);
            IProperty? xmin = entityType.FindProperty("xmin");
            Assert.NotNull(xmin);
            Assert.True(xmin.IsConcurrencyToken);
        }

        Assert.Equal("ad_wallets", model.FindEntityType(typeof(AdWallet))!.GetTableName());
        Assert.Equal("wallet_entries", model.FindEntityType(typeof(WalletEntry))!.GetTableName());
        Assert.Equal("placement_slots", model.FindEntityType(typeof(PlacementSlot))!.GetTableName());
        Assert.Equal("placement_bookings", model.FindEntityType(typeof(PlacementBooking))!.GetTableName());
        Assert.Equal("campaigns", model.FindEntityType(typeof(Campaign))!.GetTableName());
        Assert.Equal("ad_clicks", model.FindEntityType(typeof(AdClick))!.GetTableName());
        Assert.Equal("click_dedup_keys", model.FindEntityType(typeof(ClickDedupKey))!.GetTableName());
        Assert.Equal("outbox_messages", model.FindEntityType(typeof(OutboxMessage))!.GetTableName());
        Assert.Equal("inbox_messages", model.FindEntityType(typeof(InboxMessage))!.GetTableName());
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public void AdsOutboxEventMapper_MapsPublishedEventsToStableContractTypesAndSkipsInternalEvents()
    {
        FakeTimeProvider clock = new(BaseTime);
        AdsOutboxEventMapper mapper = new();
        Guid storeId = Guid.CreateVersion7();
        Money tenEgp = Money.FromMajorUnits(10m, Currency.Egp).Value;
        Money fiftyEgp = Money.FromMajorUnits(50m, Currency.Egp).Value;

        OutboxEventDescriptor? activated = mapper.Map(new CampaignActivatedDomainEvent(CampaignId.New(clock), storeId, clock));
        OutboxEventDescriptor? paused = mapper.Map(new CampaignPausedDomainEvent(CampaignId.New(clock), storeId, "Manual pause", clock));
        OutboxEventDescriptor? exhausted = mapper.Map(new CampaignBudgetExhaustedDomainEvent(CampaignId.New(clock), storeId, new DateOnly(2026, 6, 1), fiftyEgp, clock));
        OutboxEventDescriptor? booked = mapper.Map(new PlacementBookedDomainEvent(PlacementBookingId.New(clock), PlacementSlotId.New(clock), storeId, BaseTime, BaseTime.AddDays(7), fiftyEgp, clock));
        OutboxEventDescriptor? expired = mapper.Map(new PlacementExpiredDomainEvent(PlacementBookingId.New(clock), PlacementSlotId.New(clock), storeId, clock));
        OutboxEventDescriptor? toppedUp = mapper.Map(new AdWalletToppedUpDomainEvent(AdWalletId.New(clock), storeId, tenEgp, fiftyEgp, "ref", clock));
        OutboxEventDescriptor? walletLow = mapper.Map(new AdWalletLowDomainEvent(AdWalletId.New(clock), storeId, tenEgp, fiftyEgp, clock));
        OutboxEventDescriptor? clickCharged = mapper.Map(new AdClickChargedDomainEvent(AdClickId.New(clock), Guid.CreateVersion7(BaseTime), CampaignId.New(clock), storeId, Guid.CreateVersion7(BaseTime), 1, tenEgp, clock));
        OutboxEventDescriptor? invalidClick = mapper.Map(new InvalidClickDiscardedDomainEvent(AdClickId.New(clock), Guid.CreateVersion7(BaseTime), CampaignId.New(clock), storeId, Guid.CreateVersion7(BaseTime), "duplicate_session_within_window", clock));

        OutboxEventDescriptor? createdInternal = mapper.Map(new CampaignCreatedDomainEvent(CampaignId.New(clock), storeId, "Draft", clock));
        OutboxEventDescriptor? cancelledInternal = mapper.Map(new PlacementCancelledDomainEvent(PlacementBookingId.New(clock), PlacementSlotId.New(clock), storeId, clock));

        Assert.Equal(AdsEventTypes.CampaignActivated, activated?.EventType);
        Assert.IsType<CampaignActivatedIntegrationEvent>(activated?.Payload);
        Assert.Equal(AdsEventTypes.CampaignPaused, paused?.EventType);
        Assert.IsType<CampaignPausedIntegrationEvent>(paused?.Payload);
        Assert.Equal(AdsEventTypes.CampaignBudgetExhausted, exhausted?.EventType);
        Assert.IsType<CampaignBudgetExhaustedIntegrationEvent>(exhausted?.Payload);
        Assert.Equal(AdsEventTypes.PlacementBooked, booked?.EventType);
        Assert.IsType<PlacementBookedIntegrationEvent>(booked?.Payload);
        Assert.Equal(AdsEventTypes.PlacementExpired, expired?.EventType);
        Assert.IsType<PlacementExpiredIntegrationEvent>(expired?.Payload);
        Assert.Equal(AdsEventTypes.AdWalletToppedUp, toppedUp?.EventType);
        Assert.IsType<AdWalletToppedUpIntegrationEvent>(toppedUp?.Payload);
        Assert.Equal(AdsEventTypes.AdWalletLow, walletLow?.EventType);
        Assert.IsType<AdWalletLowIntegrationEvent>(walletLow?.Payload);
        Assert.Equal(AdsEventTypes.AdClickCharged, clickCharged?.EventType);
        Assert.IsType<AdClickChargedIntegrationEvent>(clickCharged?.Payload);
        Assert.Equal(AdsEventTypes.InvalidClickDiscarded, invalidClick?.EventType);
        Assert.IsType<InvalidClickDiscardedIntegrationEvent>(invalidClick?.Payload);

        Assert.Null(createdInternal);
        Assert.Null(cancelledInternal);
    }
}
