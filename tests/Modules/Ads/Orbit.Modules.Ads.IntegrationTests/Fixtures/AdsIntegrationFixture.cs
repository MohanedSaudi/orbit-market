using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ads.Domain.Auction;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Domain.Placements;
using Orbit.Modules.Ads.Domain.Wallet;
using Orbit.Modules.Ads.Infrastructure;
using Orbit.Modules.Ads.Infrastructure.Persistence;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;

using Testcontainers.PostgreSql;

namespace Orbit.Modules.Ads.IntegrationTests.Fixtures;

[CollectionDefinition(Name)]
public sealed class AdsIntegrationSuite : ICollectionFixture<AdsIntegrationFixture>
{
    public const string Name = "Ads PostgreSQL Concurrency";
}

public sealed class MutableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
{
    private long _utcTicks = initialUtcNow.UtcTicks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

    public void SetUtcNow(DateTimeOffset utcNow) => Interlocked.Exchange(ref _utcTicks, utcNow.UtcTicks);

    public void Advance(TimeSpan delta) => Interlocked.Add(ref _utcTicks, delta.Ticks);
}

public sealed class AdsIntegrationFixture : IAsyncLifetime
{
    public static readonly DateTimeOffset BaseUtcNow = new(2026, 7, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly byte[] SigningKey = "orbit-ads-concurrency-signing-key!!"u8.ToArray();

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18-alpine")
        .WithDatabase("orbit_ads_concurrency_test")
        .WithUsername("orbit_admin")
        .WithPassword("orbit_admin_pass")
        .WithCommand("-c", "max_connections=250")
        .Build();

    private ServiceProvider? _provider;
    private NpgsqlDataSource? _dataSource;

    public MutableTimeProvider Clock { get; } = new(BaseUtcNow);

    internal HmacClickTokenSigner Signer { get; } = new(SigningKey);

    public async ValueTask InitializeAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await _postgres.StartAsync(ct).ConfigureAwait(false);
        string cs = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { MaxPoolSize = 150, Timeout = 30 }.ConnectionString;
        _dataSource = NpgsqlDataSource.Create(cs);

        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(Clock);
        services.AddSingleton<IClickTokenSigner>(Signer);
        services.AddSingleton<IVendorsApi>(new ActiveVendorsApi());
        services.AddSingleton<IPaymentsApi>(new StubPaymentsApi());
        services.AddOrbitPersistence();
        services.AddAdsModule(cs);
        _provider = services.BuildServiceProvider();

        await using AsyncServiceScope scope = _provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AdsDbContext>().Database.MigrateAsync(ct).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_provider is not null) { await _provider.DisposeAsync().ConfigureAwait(false); }
        if (_dataSource is not null) { await _dataSource.DisposeAsync().ConfigureAwait(false); }
        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    public async Task ResetDatabaseAsync(CancellationToken ct)
    {
        Clock.SetUtcNow(BaseUtcNow);
        await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(
            "TRUNCATE TABLE ads.ad_clicks, ads.click_dedup_keys, ads.campaigns, ads.placement_bookings, ads.placement_slots, ads.wallet_entries, ads.ad_wallets, ads.idempotency_records, ads.outbox_messages, ads.inbox_messages;",
            cancellationToken: ct)).ConfigureAwait(false);
    }

    internal async Task<(CampaignId CampaignId, Guid StoreId, Guid ProductId)> SeedCampaignAsync(
        long bidMinor, long dailyLimitMinor, long walletMinor, long lowThresholdMinor, CancellationToken ct)
    {
        await using AsyncServiceScope scope = _provider!.CreateAsyncScope();
        AdsDbContext db = scope.ServiceProvider.GetRequiredService<AdsDbContext>();
        DateTimeOffset now = Clock.GetUtcNow();
        Guid storeId = Guid.CreateVersion7(now), productId = Guid.CreateVersion7(now);
        Campaign campaign = Campaign.Create(
            storeId, "Sponsored Campaign",
            Bid.Create(Money.FromMinorUnits(bidMinor, Currency.Egp).Value).Value,
            DailyBudget.Create(Money.FromMinorUnits(dailyLimitMinor, Currency.Egp).Value, DateOnly.FromDateTime(now.UtcDateTime)).Value,
            TargetingRule.Create([productId], [], ["electronics"]).Value, null, Clock).Value;
        campaign.Activate(Clock);
        campaign.ClearDomainEvents();
        await db.Campaigns.AddAsync(campaign, ct).ConfigureAwait(false);
        await AddWalletAsync(db, storeId, walletMinor, lowThresholdMinor, ct).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return (campaign.Id, storeId, productId);
    }

    internal async Task<(PlacementSlotId SlotId, Guid[] StoreIds)> SeedSlotAndStoresAsync(int storeCount, long walletMinor, CancellationToken ct)
    {
        await using AsyncServiceScope scope = _provider!.CreateAsyncScope();
        AdsDbContext db = scope.ServiceProvider.GetRequiredService<AdsDbContext>();
        PlacementSlot slot = PlacementSlot.Create("homepage_banner", "Homepage Banner", "بانر الصفحة الرئيسية", Money.FromMajorUnits(1000m, Currency.Egp).Value, 1, 30, Clock).Value;
        await db.PlacementSlots.AddAsync(slot, ct).ConfigureAwait(false);
        Guid[] storeIds = new Guid[storeCount];
        for (int i = 0; i < storeCount; i++)
        {
            storeIds[i] = Guid.CreateVersion7(Clock.GetUtcNow());
            await AddWalletAsync(db, storeIds[i], walletMinor, 0L, ct).ConfigureAwait(false);
        }
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return (slot.Id, storeIds);
    }

    internal async Task<Result<T>> SendAsync<T>(ICommand<T> command, CancellationToken ct)
    {
        await using AsyncServiceScope scope = _provider!.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(command, ct).ConfigureAwait(false);
    }

    internal string SignToken(CampaignId campaignId, Guid storeId, Guid productId, long priceMinor)
    {
        DateTimeOffset now = Clock.GetUtcNow();
        return Signer.Sign(new ClickTokenPayload(Guid.CreateVersion7(now), campaignId, storeId, productId, 1, Money.FromMinorUnits(priceMinor, Currency.Egp).Value, now.AddSeconds(-5), now.AddMinutes(30)));
    }

    public async Task<T> QuerySingleAsync<T>(string sql, object? param, CancellationToken ct)
    {
        await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        return await conn.QuerySingleAsync<T>(new CommandDefinition(sql, param, cancellationToken: ct)).ConfigureAwait(false);
    }

    public static Task<T[]> RunSynchronizedAsync<T>(int count, Func<int, Task<T>> action, CancellationToken ct)
    {
        TaskCompletionSource startGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int ready = 0;
        return Task.WhenAll(Enumerable.Range(0, count).Select(i => Task.Run(async () =>
        {
            if (Interlocked.Increment(ref ready) == count) { startGate.TrySetResult(); }
            await startGate.Task.ConfigureAwait(false);
            return await action(i).ConfigureAwait(false);
        }, ct)));
    }

    private async Task AddWalletAsync(AdsDbContext db, Guid storeId, long walletMinor, long lowThresholdMinor, CancellationToken ct)
    {
        AdWallet wallet = AdWallet.Create(storeId, Currency.Egp, Money.FromMinorUnits(lowThresholdMinor, Currency.Egp).Value, Clock).Value;
        if (walletMinor > 0) { wallet.TopUp(Money.FromMinorUnits(walletMinor, Currency.Egp).Value, "seed", WalletEntryKind.TopUp, Clock); }
        wallet.ClearDomainEvents();
        await db.AdWallets.AddAsync(wallet, ct).ConfigureAwait(false);
    }

    private sealed class ActiveVendorsApi : IVendorsApi
    {
        public Task<StoreDto?> GetStoreAsync(Guid storeId, CancellationToken cancellationToken) => Task.FromResult<StoreDto?>(null);
        public Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class StubPaymentsApi : IPaymentsApi
    {
        public Task<InitiatePaymentResultDto> InitiatePaymentAsync(InitiatePaymentRequestDto request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PaymentOperationResultDto> CapturePaymentAsync(CapturePaymentRequestDto request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PaymentOperationResultDto> VoidAuthorizationAsync(VoidAuthorizationRequestDto request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PaymentOperationResultDto> RefundPaymentAsync(RefundPaymentRequestDto request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PaymentIntentDto?> GetPaymentIntentAsync(Guid paymentIntentId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<VendorBalanceDto?> GetVendorBalanceAsync(Guid vendorId, string currencyCode, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<TrialBalanceDto> GetTrialBalanceAsync(DateTimeOffset asOfUtc, string currencyCode, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
