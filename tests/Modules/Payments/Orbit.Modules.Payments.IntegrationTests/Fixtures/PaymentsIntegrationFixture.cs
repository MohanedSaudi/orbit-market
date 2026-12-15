using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Payments.Application.Payouts;
using Orbit.Modules.Payments.Application.Reconciliation;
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

    internal StubSettlementReportClient SettlementReports { get; } = new();

    internal StubBankTransferGateway BankTransfers { get; } = new();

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
        services.AddSingleton<IProviderSettlementReportClient>(SettlementReports);
        services.AddSingleton<IBankTransferGateway>(BankTransfers);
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
        SettlementReports.Reset();
        BankTransfers.Reset();
        await using NpgsqlConnection conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(
            "TRUNCATE TABLE payments.category_commission_rates, payments.vendor_commission_profiles, payments.payout_lines, payments.payout_batches, payments.vendor_payout_holds, payments.support_refund_audit_entries, payments.support_refund_requests, payments.chargeback_evidences, payments.chargebacks, payments.reconciliation_discrepancies, payments.reconciliation_runs, payments.journal_lines, payments.journal_entries, payments.ledger_accounts, payments.payment_intents, payments.vendor_bank_accounts, payments.outbox_messages, payments.inbox_messages;",
            cancellationToken: ct)).ConfigureAwait(false);
    }
}

internal sealed class StubSettlementReportClient : IProviderSettlementReportClient
{
    private readonly Dictionary<(DateOnly Date, string Currency), IReadOnlyList<ProviderSettlementLine>> _reports = [];

    public string ProviderName => "paymob";

    public void SetReport(DateOnly reportDate, string currencyCode, IReadOnlyList<ProviderSettlementLine> lines) =>
        _reports[(reportDate, currencyCode.Trim().ToUpperInvariant())] = lines;

    public void Reset() => _reports.Clear();

    public Task<Result<IReadOnlyList<ProviderSettlementLine>>> FetchDailySettlementReportAsync(
        DateOnly reportDate,
        string currencyCode,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalized = currencyCode.Trim().ToUpperInvariant();
        IReadOnlyList<ProviderSettlementLine> lines = _reports.TryGetValue((reportDate, normalized), out IReadOnlyList<ProviderSettlementLine>? found)
            ? found
            : [];
        return Task.FromResult(Result.Success(lines));
    }
}

internal sealed class StubBankTransferGateway : IBankTransferGateway
{
    private readonly Dictionary<Guid, string> _vendorFailures = [];

    public string ProviderName => "bank-transfer-test-stub";

    public List<BankTransferBatchRequest> DispatchedBatches { get; } = [];

    public void FailVendor(Guid vendorId, string reason) => _vendorFailures[vendorId] = reason;

    public void Reset()
    {
        _vendorFailures.Clear();
        DispatchedBatches.Clear();
    }

    public Task<Result<BankTransferBatchResult>> DispatchBatchAsync(
        BankTransferBatchRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DispatchedBatches.Add(request);

        List<BankTransferLineResult> results = [];
        foreach (BankTransferLineRequest line in request.Lines)
        {
            if (_vendorFailures.TryGetValue(line.VendorId, out string? failureReason))
            {
                results.Add(new BankTransferLineResult(line.LineId, Accepted: false, BankTransferReference: null, FailureReason: failureReason));
            }
            else
            {
                results.Add(new BankTransferLineResult(line.LineId, Accepted: true, BankTransferReference: $"bank_test_{line.LineId.Value:N}", FailureReason: null));
            }
        }

        return Task.FromResult(Result.Success(new BankTransferBatchResult(request.BatchIdempotencyKey, results)));
    }
}
