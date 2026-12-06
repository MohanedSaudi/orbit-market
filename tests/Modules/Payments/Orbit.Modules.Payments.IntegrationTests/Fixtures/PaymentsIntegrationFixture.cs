using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Payments.Infrastructure;
using Orbit.Modules.Payments.Infrastructure.Persistence;

using Testcontainers.PostgreSql;

namespace Orbit.Modules.Payments.IntegrationTests.Fixtures;

[CollectionDefinition(Name)]
public sealed class PaymentsIntegrationSuite : ICollectionFixture<PaymentsIntegrationFixture>
{
    public const string Name = "Payments PostgreSQL Integration";
}

public sealed class MutableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
{
    private long _utcTicks = initialUtcNow.UtcTicks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

    public void SetUtcNow(DateTimeOffset utcNow) => Interlocked.Exchange(ref _utcTicks, utcNow.UtcTicks);

    public void Advance(TimeSpan delta) => Interlocked.Add(ref _utcTicks, delta.Ticks);
}

public sealed class PaymentsIntegrationFixture : IAsyncLifetime
{
    public static readonly DateTimeOffset BaseUtcNow = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18-alpine")
        .WithDatabase("orbit_payments_test")
        .WithUsername("orbit_admin")
        .WithPassword("orbit_admin_pass")
        .Build();

    private ServiceProvider? _serviceProvider;
    private NpgsqlDataSource? _dataSource;

    public MutableTimeProvider Clock { get; } = new(BaseUtcNow);

    public string ConnectionString { get; private set; } = string.Empty;

    public IServiceProvider Services => _serviceProvider!;

    public async ValueTask InitializeAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await _postgres.StartAsync(ct).ConfigureAwait(false);

        string cs = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString())
        {
            MaxPoolSize = 50,
            Timeout = 30,
        }.ConnectionString;
        ConnectionString = cs;
        _dataSource = NpgsqlDataSource.Create(cs);

        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(Clock);
        services.AddOrbitPersistence();
        services.AddPaymentsModule(cs);
        _serviceProvider = services.BuildServiceProvider();

        await using AsyncServiceScope scope = _serviceProvider.CreateAsyncScope();
        PaymentsDbContext dbContext = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        await dbContext.Database.MigrateAsync(ct).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_serviceProvider is not null)
        {
            await _serviceProvider.DisposeAsync().ConfigureAwait(false);
        }

        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    public AsyncServiceScope CreateScope() => _serviceProvider!.CreateAsyncScope();

    public Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken ct) =>
        _dataSource!.OpenConnectionAsync(ct).AsTask();

    public async Task ResetDatabaseAsync(CancellationToken ct)
    {
        Clock.SetUtcNow(BaseUtcNow);
        await using NpgsqlConnection conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(
            "TRUNCATE TABLE payments.journal_lines, payments.journal_entries, payments.ledger_accounts, payments.payment_intents, payments.vendor_bank_accounts, payments.outbox_messages, payments.inbox_messages;",
            cancellationToken: ct)).ConfigureAwait(false);
    }
}
