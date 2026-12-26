using System.Security.Cryptography;
using System.Text;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Idempotency;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Application.Clicks;
using Orbit.Modules.Ads.Application.PublicApi;
using Orbit.Modules.Ads.Contracts;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Ads.Domain.Auction;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Domain.Clicks;
using Orbit.Modules.Ads.Domain.Placements;
using Orbit.Modules.Ads.Domain.Wallet;
using Orbit.Modules.Ads.Infrastructure.Campaigns;
using Orbit.Modules.Ads.Infrastructure.Clicks;
using Orbit.Modules.Ads.Infrastructure.Fraud;
using Orbit.Modules.Ads.Infrastructure.Jobs;
using Orbit.Modules.Ads.Infrastructure.Messaging;
using Orbit.Modules.Ads.Infrastructure.Persistence;
using Orbit.Modules.Ads.Infrastructure.Placements;
using Orbit.Modules.Ads.Infrastructure.Wallet;

namespace Orbit.Modules.Ads.Infrastructure;

public static class AdsModule
{
    public const string ModuleName = "ads";
    public const string SchemaName = AdsDbContext.SchemaName;

    public static IServiceCollection AddAdsModule(
        this IServiceCollection services,
        string connectionString,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.TryAddSingleton(TimeProvider.System);

        services.AddDbContext<AdsDbContext>(options =>
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", AdsDbContext.SchemaName)));

        services.TryAddSingleton<AdsIdempotencyConnectionFactory>(_ =>
            new AdsIdempotencyConnectionFactory(new NpgsqlConnectionFactory(
                NpgsqlDataSource.Create(connectionString),
                ownsDataSources: true)));

        services.AddScoped<AdsUnitOfWork>();
        services.AddScoped<IAdsUnitOfWork>(sp => sp.GetRequiredService<AdsUnitOfWork>());
        services.AddModuleUnitOfWork<IAdsUnitOfWork, IAdsUnitOfWork>();

        services.AddModulePostgresIdempotencyStore<IAdsUnitOfWork>(
            SchemaName,
            static sp => sp.GetRequiredService<AdsIdempotencyConnectionFactory>().Inner);

        services.AddScoped<IAdWalletRepository, AdWalletRepository>();
        services.AddScoped<ICampaignRepository, CampaignRepository>();
        services.AddScoped<IPlacementBookingRepository, PlacementBookingRepository>();
        services.AddScoped<IAdsReadStore>(sp =>
            new DapperAdsReadStore(sp.GetRequiredService<AdsIdempotencyConnectionFactory>().Inner));
        services.AddScoped<IAdsApi, AdsApi>();
        services.AddScoped<IAdTopUpPaymentGateway, PaymentsAdTopUpGateway>();
        services.AddScoped<ISalesBalanceTransferGateway, PaymentsSalesBalanceTransferGateway>();
        services.AddScoped<IExpiredPlacementBatchClaimer, PostgresExpiredPlacementBatchClaimer>();
        services.AddAdsConsumers();

        services.TryAddSingleton<BotSignatureStore>();
        services.TryAddSingleton(_ => new ClickDeduplicationPolicy());
        services.TryAddSingleton<IClickTokenSigner>(_ => CreateClickTokenSigner(configuration));
        services.AddScoped<IClickDedupStore, PostgresClickDedupStore>();
        services.AddScoped<IClickFraudFilter, ClickFraudFilter>();
        services.AddScoped<IAtomicBudgetCounter, AtomicBudgetCounter>();
        services.AddScoped<IAtomicWalletDebit, AtomicWalletDebit>();
        services.AddScoped<IClickLogWriter, ClickLogWriter>();
        services.AddScoped<IAdsOutboxWriter, AdsOutboxWriter>();

        services.TryAddSingleton(new ExpirePlacementsOptions());
        services.AddTransient<ExpirePlacementsJob>();
        services.TryAddSingleton(new DailyBudgetResetOptions());
        services.AddTransient<DailyBudgetResetJob>();
        services.TryAddSingleton(new AdSpendSettlementOptions());
        services.AddTransient<AdSpendSettlementJob>();
        services.TryAddSingleton(new QualityScoreRefreshOptions());
        services.AddTransient<QualityScoreRefreshJob>();

        services.AddOrbitDispatcher(options =>
            options.RegisterServicesFromAssemblyContaining<IAdsUnitOfWork>());

        return services;
    }

    private sealed class AdsIdempotencyConnectionFactory(NpgsqlConnectionFactory inner) : IDisposable, IAsyncDisposable
    {
        public IDbConnectionFactory Inner => inner;

        public void Dispose() => inner.Dispose();

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    public static IntegrationEventTypeRegistry RegisterAdsIntegrationEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<CampaignActivatedIntegrationEvent>(AdsEventTypes.CampaignActivated, version: 1);
        registry.Register<CampaignPausedIntegrationEvent>(AdsEventTypes.CampaignPaused, version: 1);
        registry.Register<CampaignBudgetExhaustedIntegrationEvent>(AdsEventTypes.CampaignBudgetExhausted, version: 1);
        registry.Register<PlacementBookedIntegrationEvent>(AdsEventTypes.PlacementBooked, version: 1);
        registry.Register<PlacementExpiredIntegrationEvent>(AdsEventTypes.PlacementExpired, version: 1);
        registry.Register<AdWalletToppedUpIntegrationEvent>(AdsEventTypes.AdWalletToppedUp, version: 1);
        registry.Register<AdWalletLowIntegrationEvent>(AdsEventTypes.AdWalletLow, version: 1);
        registry.Register<AdClickChargedIntegrationEvent>(AdsEventTypes.AdClickCharged, version: 1);
        registry.Register<InvalidClickDiscardedIntegrationEvent>(AdsEventTypes.InvalidClickDiscarded, version: 1);
        registry.Register<AdSpendSettledIntegrationEvent>(AdsEventTypes.AdSpendSettled, version: 1);
        registry.RegisterAdsConsumedEvents();

        return registry;
    }

    private static HmacClickTokenSigner CreateClickTokenSigner(IConfiguration? configuration)
    {
        string? configuredKey = configuration?["Ads:ClickTokenSigningKey"];
        if (string.IsNullOrWhiteSpace(configuredKey))
        {
            return new HmacClickTokenSigner(RandomNumberGenerator.GetBytes(32));
        }

        byte[] keyBytes;
        try
        {
            keyBytes = Convert.FromBase64String(configuredKey);
            if (keyBytes.Length < 32)
            {
                keyBytes = Encoding.UTF8.GetBytes(configuredKey);
            }
        }
        catch (FormatException)
        {
            keyBytes = Encoding.UTF8.GetBytes(configuredKey);
        }

        return new HmacClickTokenSigner(keyBytes);
    }
}
