using System.Text.Json;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Clicks.RecordClick;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Ads.Domain.Auction;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Domain.Clicks;
using Orbit.Modules.Ads.Domain.Wallet;
using Orbit.Modules.Ads.Infrastructure;
using Orbit.Modules.Ads.Infrastructure.Jobs;
using Orbit.Modules.Ads.Infrastructure.Persistence;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Vendors.Contracts;

using Testcontainers.PostgreSql;

namespace Orbit.Modules.Ads.Application.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class AdsRecordClickIntegrationTests : IAsyncLifetime
{
    private static readonly byte[] SigningKey = "orbit-ads-integration-signing-key-32!"u8.ToArray();

    private static readonly JsonSerializerOptions OutboxJsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = null,
    };

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18-alpine")
        .WithDatabase("orbit_ads_clicks_test")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task RecordClick_SameSessionWithinWindowAndBot_ChargesOnceAndEmitsInvalidClickDiscarded()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset baseTime = new(2026, 7, 1, 10, 0, 0, TimeSpan.Zero);
        FakeTimeProvider clock = new(baseTime);
        HmacClickTokenSigner signer = new(SigningKey);

        await using ServiceProvider provider = await BuildProviderAsync(clock, signer, ct);
        (CampaignId campaignId, Guid storeId, Guid productId) = await SeedCampaignAndWalletAsync(
            provider,
            clock,
            dailyLimitMinor: 10_000L,
            walletBalanceMinor: 50_000L,
            lowBalanceThresholdMinor: 0L,
            ct);

        string token1 = SignToken(signer, campaignId, storeId, productId, 250L, clock);

        // 1. First click succeeds and charges 250 minor units
        Result<RecordClickResult> first = await DispatchClickAsync(
            provider,
            new RecordClickCommand(token1, "sess-buyer-1", "Mozilla/5.0 Chrome/126.0", "ip-1"),
            ct);
        Assert.True(first.IsSuccess);
        Assert.True(first.Value.Charged);
        Assert.Equal(250L, first.Value.ChargedAmountMinorUnits);
        Assert.Equal(49_750L, first.Value.WalletBalanceAfterMinorUnits);

        // 2. Second click from same session 5 min later => InvalidClickDiscarded, 0 charge
        clock.Advance(TimeSpan.FromMinutes(5));
        Result<RecordClickResult> duplicate = await DispatchClickAsync(
            provider,
            new RecordClickCommand(token1, "sess-buyer-1", "Mozilla/5.0 Chrome/126.0", "ip-1"),
            ct);
        Assert.True(duplicate.IsSuccess);
        Assert.False(duplicate.Value.Charged);
        Assert.Equal(0L, duplicate.Value.ChargedAmountMinorUnits);
        Assert.Equal(nameof(ClickValidity.DuplicateSession), duplicate.Value.Validity);

        // 3. Bot UA click => InvalidClickDiscarded, 0 charge
        Result<RecordClickResult> bot = await DispatchClickAsync(
            provider,
            new RecordClickCommand(token1, "sess-bot-9", "Mozilla/5.0 (compatible; Googlebot/2.1)", "ip-bot"),
            ct);
        Assert.True(bot.IsSuccess);
        Assert.False(bot.Value.Charged);
        Assert.Equal(nameof(ClickValidity.Bot), bot.Value.Validity);
        Assert.Equal(0L, bot.Value.ChargedAmountMinorUnits);

        await using (NpgsqlConnection conn = new(_postgres.GetConnectionString()))
        {
            await conn.OpenAsync(ct);
            long spent = await conn.ExecuteScalarAsync<long>(
                "SELECT daily_budget_spent_minor_units FROM ads.campaigns WHERE id = @Id",
                new { Id = campaignId.Value });
            long balance = await conn.ExecuteScalarAsync<long>(
                "SELECT balance_minor_units FROM ads.ad_wallets WHERE store_id = @StoreId",
                new { StoreId = storeId });
            int chargedEvents = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM ads.outbox_messages WHERE type = @Type AND aggregate_id IN (SELECT id::text FROM ads.ad_clicks WHERE campaign_id = @CampaignId)",
                new { Type = AdsEventTypes.AdClickCharged, CampaignId = campaignId.Value });
            int discardedEvents = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM ads.outbox_messages WHERE type = @Type AND aggregate_id IN (SELECT id::text FROM ads.ad_clicks WHERE campaign_id = @CampaignId)",
                new { Type = AdsEventTypes.InvalidClickDiscarded, CampaignId = campaignId.Value });

            Assert.Equal(250L, spent);
            Assert.Equal(49_750L, balance);
            Assert.Equal(1, chargedEvents);
            Assert.Equal(2, discardedEvents);
        }

        // 4. Advance past 15-min dedup window and issue fresh token => same session charges again
        clock.Advance(TimeSpan.FromMinutes(16));
        string token2 = SignToken(signer, campaignId, storeId, productId, 250L, clock);
        Result<RecordClickResult> afterWindow = await DispatchClickAsync(
            provider,
            new RecordClickCommand(token2, "sess-buyer-1", "Mozilla/5.0 Chrome/126.0", "ip-1"),
            ct);
        Assert.True(afterWindow.IsSuccess);
        Assert.True(afterWindow.Value.Charged);
        Assert.Equal(49_500L, afterWindow.Value.WalletBalanceAfterMinorUnits);
    }

    [Fact]
    public async Task RecordClick_FiftyConcurrentClicksWithOneClickOfBudgetLeft_ChargesExactlyOnce()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset baseTime = new(2026, 7, 2, 12, 0, 0, TimeSpan.Zero);
        FakeTimeProvider clock = new(baseTime);
        HmacClickTokenSigner signer = new(SigningKey);

        await using ServiceProvider provider = await BuildProviderAsync(clock, signer, ct);
        (CampaignId campaignId, Guid storeId, Guid productId) = await SeedCampaignAndWalletAsync(
            provider,
            clock,
            dailyLimitMinor: 300L, // Exactly 1 click of budget left
            walletBalanceMinor: 100_000L,
            lowBalanceThresholdMinor: 99_800L, // Triggers AdWalletLow on the 1 winning click
            ct);

        Task<Result<RecordClickResult>>[] tasks = Enumerable.Range(0, 50)
            .Select(i => DispatchClickAsync(
                provider,
                new RecordClickCommand(SignToken(signer, campaignId, storeId, productId, 300L, clock), $"concurrent-sess-{i}", "Mozilla/5.0 Safari/605.1", $"ip-{i}"),
                ct))
            .ToArray();

        Result<RecordClickResult>[] results = await Task.WhenAll(tasks);

        Result<RecordClickResult>[] winners = [.. results.Where(static r => r.IsSuccess && r.Value.Charged)];
        Result<RecordClickResult>[] failures = [.. results.Where(static r => r.IsFailure)];

        Assert.Single(winners);
        Assert.Equal(49, failures.Length);
        Assert.All(failures, f => Assert.Equal(CampaignErrors.DailyBudgetExceeded, f.Error));

        await using NpgsqlConnection conn = new(_postgres.GetConnectionString());
        await conn.OpenAsync(ct);

        (long Spent, string Status) campaignRow = await conn.QuerySingleAsync<(long, string)>(
            "SELECT daily_budget_spent_minor_units, status FROM ads.campaigns WHERE id = @Id",
            new { Id = campaignId.Value });
        long walletBalance = await conn.ExecuteScalarAsync<long>(
            "SELECT balance_minor_units FROM ads.ad_wallets WHERE store_id = @StoreId",
            new { StoreId = storeId });
        int clickEntries = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM ads.wallet_entries WHERE kind = 'ClickCharge' AND wallet_id = (SELECT id FROM ads.ad_wallets WHERE store_id = @StoreId)",
            new { StoreId = storeId });
        int budgetExhaustedEvents = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM ads.outbox_messages WHERE type = @Type AND aggregate_id = @CampaignId",
            new { Type = AdsEventTypes.CampaignBudgetExhausted, CampaignId = campaignId.Value.ToString() });
        int walletLowEvents = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM ads.outbox_messages WHERE type = @Type AND aggregate_id = (SELECT id::text FROM ads.ad_wallets WHERE store_id = @StoreId)",
            new { Type = AdsEventTypes.AdWalletLow, StoreId = storeId });

        Assert.Equal(300L, campaignRow.Spent);
        Assert.Equal(nameof(CampaignStatus.BudgetExhausted), campaignRow.Status);
        Assert.Equal(99_700L, walletBalance);
        Assert.Equal(1, clickEntries);
        Assert.Equal(1, budgetExhaustedEvents);
        Assert.Equal(1, walletLowEvents);
    }

    [Fact]
    public async Task RecordClick_InsufficientWalletBalance_RollsBackBudgetSpendAtomically()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset baseTime = new(2026, 7, 3, 9, 0, 0, TimeSpan.Zero);
        FakeTimeProvider clock = new(baseTime);
        HmacClickTokenSigner signer = new(SigningKey);

        await using ServiceProvider provider = await BuildProviderAsync(clock, signer, ct);
        (CampaignId campaignId, Guid storeId, Guid productId) = await SeedCampaignAndWalletAsync(
            provider,
            clock,
            dailyLimitMinor: 1_000L,
            walletBalanceMinor: 100L, // Less than 250 click price
            lowBalanceThresholdMinor: 0L,
            ct);

        string token = SignToken(signer, campaignId, storeId, productId, 250L, clock);
        Result<RecordClickResult> result = await DispatchClickAsync(
            provider,
            new RecordClickCommand(token, "sess-low-wallet", "Mozilla/5.0 Chrome/126.0", null),
            ct);

        Assert.True(result.IsFailure);
        Assert.Equal(WalletErrors.InsufficientBalance, result.Error);

        await using NpgsqlConnection conn = new(_postgres.GetConnectionString());
        await conn.OpenAsync(ct);

        long spent = await conn.ExecuteScalarAsync<long>(
            "SELECT daily_budget_spent_minor_units FROM ads.campaigns WHERE id = @Id",
            new { Id = campaignId.Value });
        long balance = await conn.ExecuteScalarAsync<long>(
            "SELECT balance_minor_units FROM ads.ad_wallets WHERE store_id = @StoreId",
            new { StoreId = storeId });
        int clickCount = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM ads.ad_clicks WHERE campaign_id = @Id",
            new { Id = campaignId.Value });

        Assert.Equal(0L, spent);
        Assert.Equal(100L, balance);
        Assert.Equal(0, clickCount);
    }

    [Fact]
    public async Task DailyBudgetResetJob_And_AdSpendSettlementJob_ResetBudgetsAndRollupHourlyToPaymentsOutbox()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset day1 = new(2026, 7, 4, 15, 0, 0, TimeSpan.Zero);
        FakeTimeProvider clock = new(day1);
        HmacClickTokenSigner signer = new(SigningKey);

        await using ServiceProvider provider = await BuildProviderAsync(clock, signer, ct);

        // Campaign A: 600 limit => 3 clicks of 200 exhaust it!
        (CampaignId campaignA, Guid storeA, Guid productA) = await SeedCampaignAndWalletAsync(
            provider,
            clock,
            dailyLimitMinor: 600L,
            walletBalanceMinor: 20_000L,
            lowBalanceThresholdMinor: 0L,
            ct);

        // Campaign B: 5000 limit => 2 clicks of 350 leave it Active
        (CampaignId campaignB, Guid storeB, Guid productB) = await SeedCampaignAndWalletAsync(
            provider,
            clock,
            dailyLimitMinor: 5_000L,
            walletBalanceMinor: 20_000L,
            lowBalanceThresholdMinor: 0L,
            ct);

        string tokenA = SignToken(signer, campaignA, storeA, productA, 200L, clock);

        // 3 valid clicks + 1 duplicate on Campaign A; 2 valid clicks on Campaign B
        Assert.True((await DispatchClickAsync(provider, new RecordClickCommand(tokenA, "a-1", "Mozilla/5.0", null), ct)).Value.Charged);
        Assert.False((await DispatchClickAsync(provider, new RecordClickCommand(tokenA, "a-1", "Mozilla/5.0", null), ct)).Value.Charged);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True((await DispatchClickAsync(provider, new RecordClickCommand(SignToken(signer, campaignA, storeA, productA, 200L, clock), "a-2", "Mozilla/5.0", null), ct)).Value.Charged);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True((await DispatchClickAsync(provider, new RecordClickCommand(SignToken(signer, campaignA, storeA, productA, 200L, clock), "a-3", "Mozilla/5.0", null), ct)).Value.Charged);

        Assert.True((await DispatchClickAsync(provider, new RecordClickCommand(SignToken(signer, campaignB, storeB, productB, 350L, clock), "b-1", "Mozilla/5.0", null), ct)).Value.Charged);
        Assert.True((await DispatchClickAsync(provider, new RecordClickCommand(SignToken(signer, campaignB, storeB, productB, 350L, clock), "b-2", "Mozilla/5.0", null), ct)).Value.Charged);

        // 1. Run hourly AdSpendSettlementJob (AR-07)
        AdSpendSettlementJob settlementJob = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new AdSpendSettlementOptions { CampaignsPerBatch = 10, ClicksPerCampaignBatch = 100, MaxBatchesPerRun = 10 },
            clock,
            NullLogger<AdSpendSettlementJob>.Instance);

        AdSpendSettlementJobResult settlement1 = await settlementJob.ExecuteAsync(ct);
        Assert.Equal(2, settlement1.BatchesSettled);
        Assert.Equal(5, settlement1.ClicksSettled);
        Assert.Equal(1_300L, settlement1.TotalAmountMinorUnits);

        // Re-running settlement immediately settles 0 rows (idempotent, no double settlement)
        AdSpendSettlementJobResult settlement2 = await settlementJob.ExecuteAsync(ct);
        Assert.Equal(0, settlement2.BatchesSettled);
        Assert.Equal(0, settlement2.ClicksSettled);

        await using (NpgsqlConnection conn = new(_postgres.GetConnectionString()))
        {
            await conn.OpenAsync(ct);
            List<string> payloads =
            [
                .. await conn.QueryAsync<string>(
                    "SELECT payload FROM ads.outbox_messages WHERE type = @Type",
                    new { Type = AdsEventTypes.AdSpendSettled }),
            ];

            List<AdSpendSettledIntegrationEvent> events =
            [
                .. payloads.Select(p => JsonSerializer.Deserialize<AdSpendSettledIntegrationEvent>(p, OutboxJsonOptions)!),
            ];

            AdSpendSettledIntegrationEvent settledA = Assert.Single(events, e => e.CampaignId == campaignA.Value);
            Assert.Equal(storeA, settledA.StoreId);
            Assert.Equal(3, settledA.ClickCount);
            Assert.Equal(600L, settledA.TotalAmountMinorUnits);
            Assert.Equal("EGP", settledA.CurrencyCode);

            AdSpendSettledIntegrationEvent settledB = Assert.Single(events, e => e.CampaignId == campaignB.Value);
            Assert.Equal(storeB, settledB.StoreId);
            Assert.Equal(2, settledB.ClickCount);
            Assert.Equal(700L, settledB.TotalAmountMinorUnits);

            int invalidSettled = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM ads.ad_clicks WHERE validity <> 'Valid' AND settlement_batch_id IS NOT NULL");
            Assert.Equal(0, invalidSettled);
        }

        // 2. Advance clock to next UTC day and run DailyBudgetResetJob
        clock.SetUtcNow(new DateTimeOffset(2026, 7, 5, 0, 5, 0, TimeSpan.Zero));
        DailyBudgetResetJob resetJob = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new DailyBudgetResetOptions { BatchSize = 10, MaxBatchesPerRun = 10 },
            clock,
            NullLogger<DailyBudgetResetJob>.Instance);

        DailyBudgetResetJobResult reset1 = await resetJob.ExecuteAsync(ct);
        Assert.Equal(2, reset1.TotalReset);
        Assert.Equal(1, reset1.Reactivated); // Only Campaign A was BudgetExhausted

        // Re-running same day is a no-op
        DailyBudgetResetJobResult reset2 = await resetJob.ExecuteAsync(ct);
        Assert.Equal(0, reset2.TotalReset);
        Assert.Equal(0, reset2.Reactivated);

        await using (NpgsqlConnection conn = new(_postgres.GetConnectionString()))
        {
            await conn.OpenAsync(ct);
            (long SpentA, string StatusA, DateOnly DateA) = await conn.QuerySingleAsync<(long, string, DateOnly)>(
                "SELECT daily_budget_spent_minor_units, status, daily_budget_date FROM ads.campaigns WHERE id = @Id",
                new { Id = campaignA.Value });

            Assert.Equal(0L, SpentA);
            Assert.Equal(nameof(CampaignStatus.Active), StatusA);
            Assert.Equal(new DateOnly(2026, 7, 5), DateA);

            int activatedOutboxA = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM ads.outbox_messages WHERE type = @Type AND aggregate_id = @CampaignId",
                new { Type = AdsEventTypes.CampaignActivated, CampaignId = campaignA.Value.ToString() });
            Assert.Equal(1, activatedOutboxA);
        }
    }

    private async Task<ServiceProvider> BuildProviderAsync(
        FakeTimeProvider clock,
        HmacClickTokenSigner signer,
        CancellationToken ct)
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<IClickTokenSigner>(signer);
        services.AddSingleton<IVendorsApi>(new FakeVendorsApi());
        services.AddSingleton<IPaymentsApi, StubPaymentsApi>();
        services.AddAdsModule(_postgres.GetConnectionString());

        ServiceProvider provider = services.BuildServiceProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        AdsDbContext db = scope.ServiceProvider.GetRequiredService<AdsDbContext>();
        await db.Database.MigrateAsync(ct);
        return provider;
    }

    private static async Task<(CampaignId CampaignId, Guid StoreId, Guid ProductId)> SeedCampaignAndWalletAsync(
        ServiceProvider provider,
        FakeTimeProvider clock,
        long dailyLimitMinor,
        long walletBalanceMinor,
        long lowBalanceThresholdMinor,
        CancellationToken ct)
    {
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        AdsDbContext db = scope.ServiceProvider.GetRequiredService<AdsDbContext>();

        DateTimeOffset now = clock.GetUtcNow();
        Guid storeId = Guid.CreateVersion7(now);
        Guid productId = Guid.CreateVersion7(now);

        Campaign campaign = Campaign.Create(
            storeId,
            "Sponsored Search Campaign",
            Bid.Create(Money.FromMinorUnits(Math.Min(dailyLimitMinor, 500L), Currency.Egp).Value).Value,
            DailyBudget.Create(
                Money.FromMinorUnits(dailyLimitMinor, Currency.Egp).Value,
                DateOnly.FromDateTime(now.UtcDateTime)).Value,
            TargetingRule.Create([productId], [], ["electronics"]).Value,
            schedule: null,
            clock).Value;
        campaign.Activate(clock);
        campaign.ClearDomainEvents();
        await db.Campaigns.AddAsync(campaign, ct);

        AdWallet wallet = AdWallet.Create(
            storeId,
            Currency.Egp,
            Money.FromMinorUnits(lowBalanceThresholdMinor, Currency.Egp).Value,
            clock).Value;
        if (walletBalanceMinor > 0)
        {
            wallet.TopUp(
                Money.FromMinorUnits(walletBalanceMinor, Currency.Egp).Value,
                "seed-wallet",
                WalletEntryKind.TopUp,
                clock);
        }

        wallet.ClearDomainEvents();
        await db.AdWallets.AddAsync(wallet, ct);
        await db.SaveChangesAsync(ct);

        return (campaign.Id, storeId, productId);
    }

    private static string SignToken(
        HmacClickTokenSigner signer,
        CampaignId campaignId,
        Guid storeId,
        Guid productId,
        long priceMinor,
        FakeTimeProvider clock)
    {
        DateTimeOffset now = clock.GetUtcNow();
        return signer.Sign(new ClickTokenPayload(
            Guid.CreateVersion7(now),
            campaignId,
            storeId,
            productId,
            SlotPosition: 1,
            Money.FromMinorUnits(priceMinor, Currency.Egp).Value,
            now.AddSeconds(-5),
            now.AddMinutes(30)));
    }

    private static async Task<Result<RecordClickResult>> DispatchClickAsync(
        ServiceProvider provider,
        RecordClickCommand command,
        CancellationToken ct)
    {
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
        return await dispatcher.SendAsync(command, ct).ConfigureAwait(false);
    }

    private sealed class StubPaymentsApi : IPaymentsApi
    {
        public Task<InitiatePaymentResultDto> InitiatePaymentAsync(InitiatePaymentRequestDto request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PaymentOperationResultDto> CapturePaymentAsync(CapturePaymentRequestDto request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PaymentOperationResultDto> VoidAuthorizationAsync(VoidAuthorizationRequestDto request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PaymentOperationResultDto> RefundPaymentAsync(RefundPaymentRequestDto request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PaymentIntentDto?> GetPaymentIntentAsync(Guid paymentIntentId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<VendorBalanceDto?> GetVendorBalanceAsync(Guid vendorId, string currencyCode, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<TrialBalanceDto> GetTrialBalanceAsync(DateTimeOffset asOfUtc, string currencyCode, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
