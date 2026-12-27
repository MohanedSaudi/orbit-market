using System.Text.Json;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Clicks.RecordClick;
using Orbit.Modules.Ads.Application.Placements.BookPlacement;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Ads.Domain.Auction;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Domain.Clicks;
using Orbit.Modules.Ads.Domain.Placements;
using Orbit.Modules.Ads.IntegrationTests.Fixtures;

namespace Orbit.Modules.Ads.IntegrationTests;

[Collection(AdsIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class AdsConcurrencyAndFraudIntegrationTests(AdsIntegrationFixture fixture)
{
    private static readonly JsonSerializerOptions OutboxJsonOptions = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = null };

    [Fact]
    public async Task RecordClick_FiftyParallelClicksOnOneClickBudget_ChargesExactlyOneAndPublishesExhausted()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        (CampaignId campaignId, Guid storeId, Guid productId) = await fixture.SeedCampaignAsync(
            bidMinor: 300L, dailyLimitMinor: 300L, walletMinor: 100_000L, lowThresholdMinor: 99_800L, ct);
        string[] tokens = [.. Enumerable.Range(0, 50).Select(_ => fixture.SignToken(campaignId, storeId, productId, 300L))];

        Result<RecordClickResult>[] results = await AdsIntegrationFixture.RunSynchronizedAsync(
            50,
            i => fixture.SendAsync(new RecordClickCommand(tokens[i], $"buyer-{i}", "Mozilla/5.0 Chrome/126.0", $"ip-{i}"), ct),
            ct);

        Result<RecordClickResult> winner = Assert.Single(results, static r => r.IsSuccess && r.Value.Charged);
        Assert.Equal(300L, winner.Value.ChargedAmountMinorUnits);
        Assert.Equal(99_700L, winner.Value.WalletBalanceAfterMinorUnits);

        Result<RecordClickResult>[] failures = [.. results.Where(static r => r.IsFailure)];
        Assert.Equal(49, failures.Length);
        Assert.All(failures, f => Assert.Equal(CampaignErrors.DailyBudgetExceeded, f.Error));

        (long spent, string status) = await fixture.QuerySingleAsync<(long, string)>(
            "SELECT daily_budget_spent_minor_units, status FROM ads.campaigns WHERE id = @Id;", new { Id = campaignId.Value }, ct);
        Assert.Equal((300L, nameof(CampaignStatus.BudgetExhausted)), (spent, status));
        Assert.Equal(99_700L, await fixture.QuerySingleAsync<long>("SELECT balance_minor_units FROM ads.ad_wallets WHERE store_id = @StoreId;", new { StoreId = storeId }, ct));
        Assert.Equal(1, await fixture.QuerySingleAsync<int>("SELECT COUNT(*) FROM ads.wallet_entries WHERE kind = 'ClickCharge';", null, ct));
        Assert.Equal(1, await fixture.QuerySingleAsync<int>("SELECT COUNT(*) FROM ads.outbox_messages WHERE type = @Type AND aggregate_id = @Id;", new { Type = AdsEventTypes.CampaignBudgetExhausted, Id = campaignId.Value.ToString() }, ct));
        Assert.Equal(1, await fixture.QuerySingleAsync<int>("SELECT COUNT(*) FROM ads.outbox_messages WHERE type = @Type;", new { Type = AdsEventTypes.AdClickCharged }, ct));
        Assert.Equal(1, await fixture.QuerySingleAsync<int>("SELECT COUNT(*) FROM ads.outbox_messages WHERE type = @Type;", new { Type = AdsEventTypes.AdWalletLow }, ct));
    }

    [Fact]
    public async Task RecordClick_ParallelDuplicateSessionAndBotClicks_ChargesOnceAndDiscardsDuplicates()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        (CampaignId campaignId, Guid storeId, Guid productId) = await fixture.SeedCampaignAsync(
            bidMinor: 250L, dailyLimitMinor: 10_000L, walletMinor: 50_000L, lowThresholdMinor: 0L, ct);
        string token = fixture.SignToken(campaignId, storeId, productId, 250L);

        Result<RecordClickResult>[] sameSession = await AdsIntegrationFixture.RunSynchronizedAsync(
            20,
            _ => fixture.SendAsync(new RecordClickCommand(token, "same-session-1", "Mozilla/5.0 Chrome/126.0", "ip-1"), ct),
            ct);

        Assert.Single(sameSession, static r => r.IsSuccess && r.Value.Charged);
        Result<RecordClickResult>[] duplicates = [.. sameSession.Where(static r => r.IsSuccess && !r.Value.Charged)];
        Assert.Equal(19, duplicates.Length);
        Assert.All(duplicates, d =>
        {
            Assert.Equal(0L, d.Value.ChargedAmountMinorUnits);
            Assert.Equal(nameof(ClickValidity.DuplicateSession), d.Value.Validity);
        });

        Result<RecordClickResult> bot = await fixture.SendAsync(
            new RecordClickCommand(token, "bot-session", "Mozilla/5.0 (compatible; Googlebot/2.1)", "ip-bot"), ct);
        Assert.True(bot.IsSuccess);
        Assert.False(bot.Value.Charged);
        Assert.Equal(0L, bot.Value.ChargedAmountMinorUnits);
        Assert.Equal(nameof(ClickValidity.Bot), bot.Value.Validity);

        Assert.Equal(250L, await fixture.QuerySingleAsync<long>("SELECT daily_budget_spent_minor_units FROM ads.campaigns WHERE id = @Id;", new { Id = campaignId.Value }, ct));
        Assert.Equal(49_750L, await fixture.QuerySingleAsync<long>("SELECT balance_minor_units FROM ads.ad_wallets WHERE store_id = @StoreId;", new { StoreId = storeId }, ct));
        Assert.Equal(1, await fixture.QuerySingleAsync<int>("SELECT COUNT(*) FROM ads.outbox_messages WHERE type = @Type;", new { Type = AdsEventTypes.AdClickCharged }, ct));
        Assert.Equal(20, await fixture.QuerySingleAsync<int>("SELECT COUNT(*) FROM ads.outbox_messages WHERE type = @Type;", new { Type = AdsEventTypes.InvalidClickDiscarded }, ct));

        fixture.Clock.Advance(TimeSpan.FromMinutes(16));
        string freshToken = fixture.SignToken(campaignId, storeId, productId, 250L);
        Result<RecordClickResult> afterWindow = await fixture.SendAsync(
            new RecordClickCommand(freshToken, "same-session-1", "Mozilla/5.0 Chrome/126.0", "ip-1"), ct);
        Assert.True(afterWindow.IsSuccess && afterWindow.Value.Charged);
        Assert.Equal(49_500L, afterWindow.Value.WalletBalanceAfterMinorUnits);
    }

    [Fact]
    public async Task BookPlacement_TenParallelOverlappingBookings_AllowsOneReturnsConflictForRestWithZeroDebit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        (PlacementSlotId slotId, Guid[] storeIds) = await fixture.SeedSlotAndStoresAsync(storeCount: 10, walletMinor: 1_000_000L, ct);
        DateTimeOffset startsAt = AdsIntegrationFixture.BaseUtcNow.AddDays(1);
        DateTimeOffset endsAt = AdsIntegrationFixture.BaseUtcNow.AddDays(8);

        Result<BookPlacementResult>[] results = await AdsIntegrationFixture.RunSynchronizedAsync(
            storeIds.Length,
            i => fixture.SendAsync(new BookPlacementCommand(slotId.Value, storeIds[i], startsAt.AddDays(i % 2), endsAt.AddDays(i % 2), $"https://cdn.orbit.example/{i}.webp", $"book-{i}"), ct),
            ct);

        Result<BookPlacementResult> winner = Assert.Single(results, static r => r.IsSuccess);
        Assert.Equal((700_000L, 300_000L), (winner.Value.TotalFeeMinorUnits, winner.Value.WalletBalanceAfterMinorUnits));

        Result<BookPlacementResult>[] conflicts = [.. results.Where(static r => r.IsFailure)];
        Assert.Equal(9, conflicts.Length);
        Assert.All(conflicts, c =>
        {
            Assert.Equal(BookingErrors.SlotConflict, c.Error);
            Assert.Equal(ErrorType.Conflict, c.Error.Type);
        });

        Assert.Equal(1, await fixture.QuerySingleAsync<int>("SELECT COUNT(*) FROM ads.placement_bookings;", null, ct));
        Assert.Equal(1, await fixture.QuerySingleAsync<int>("SELECT COUNT(*) FROM ads.outbox_messages WHERE type = @Type;", new { Type = AdsEventTypes.PlacementBooked }, ct));
        Assert.Equal(9, await fixture.QuerySingleAsync<int>("SELECT COUNT(*) FROM ads.ad_wallets WHERE balance_minor_units = 1000000;", null, ct));
    }

    [Fact]
    public async Task AuctionSecondPrice_SignedClickToken_ChargesSecondPriceAndRejectsTamperedOrExpiredTokens()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        (CampaignId winnerCampaignId, Guid winnerStoreId, Guid winnerProductId) = await fixture.SeedCampaignAsync(
            bidMinor: 500L, dailyLimitMinor: 10_000L, walletMinor: 50_000L, lowThresholdMinor: 0L, ct);
        (CampaignId runnerUpCampaignId, Guid runnerUpStoreId, Guid runnerUpProductId) = await fixture.SeedCampaignAsync(
            bidMinor: 400L, dailyLimitMinor: 10_000L, walletMinor: 50_000L, lowThresholdMinor: 0L, ct);

        AuctionEngine engine = new(fixture.Signer, fixture.Clock);
        AuctionResult auction = engine.Run(new AuctionRequest(
            [
                new(winnerCampaignId, winnerStoreId, winnerProductId, Bid.Create(Money.FromMinorUnits(500L, Currency.Egp).Value).Value, QualityScore.Create(0.80m).Value),
                new(runnerUpCampaignId, runnerUpStoreId, runnerUpProductId, Bid.Create(Money.FromMinorUnits(400L, Currency.Egp).Value).Value, QualityScore.Create(0.70m).Value),
            ],
            SlotCount: 1,
            TokenTtl: TimeSpan.FromMinutes(10))).Value;

        AuctionWinner slotWinner = Assert.Single(auction.Winners);
        Assert.Equal(winnerCampaignId, slotWinner.CampaignId);
        Assert.Equal(351L, slotWinner.ClickPrice.MinorUnits);

        Result<RecordClickResult> click = await fixture.SendAsync(
            new RecordClickCommand(slotWinner.ClickToken, "shopper-second-price", "Mozilla/5.0 Chrome/126.0", "ip-2"), ct);
        Assert.True(click.IsSuccess && click.Value.Charged);
        Assert.Equal((351L, 49_649L), (click.Value.ChargedAmountMinorUnits, click.Value.WalletBalanceAfterMinorUnits));
        Assert.Equal(351L, await fixture.QuerySingleAsync<long>("SELECT daily_budget_spent_minor_units FROM ads.campaigns WHERE id = @Id;", new { Id = winnerCampaignId.Value }, ct));

        string outboxPayload = await fixture.QuerySingleAsync<string>("SELECT payload FROM ads.outbox_messages WHERE type = @Type;", new { Type = AdsEventTypes.AdClickCharged }, ct);
        AdClickChargedIntegrationEvent chargedEvent = JsonSerializer.Deserialize<AdClickChargedIntegrationEvent>(outboxPayload, OutboxJsonOptions)!;
        Assert.Equal(351L, chargedEvent.ChargedAmountMinorUnits);

        Result<RecordClickResult> tampered = await fixture.SendAsync(
            new RecordClickCommand(slotWinner.ClickToken + "tamper", "shopper-tamper", "Mozilla/5.0", null), ct);
        Assert.Equal(AuctionErrors.InvalidClickToken, tampered.Error);

        fixture.Clock.Advance(TimeSpan.FromMinutes(11));
        Result<RecordClickResult> expired = await fixture.SendAsync(
            new RecordClickCommand(slotWinner.ClickToken, "shopper-expired", "Mozilla/5.0", null), ct);
        Assert.Equal(AuctionErrors.ExpiredClickToken, expired.Error);
        Assert.Equal(351L, await fixture.QuerySingleAsync<long>("SELECT daily_budget_spent_minor_units FROM ads.campaigns WHERE id = @Id;", new { Id = winnerCampaignId.Value }, ct));
    }
}
