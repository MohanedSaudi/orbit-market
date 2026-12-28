using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Fulfillment.Contracts;
using Orbit.Modules.Fulfillment.Contracts.Dtos;
using Orbit.Modules.Identity.Contracts;
using Orbit.Modules.Identity.Contracts.Dtos;
using Orbit.Modules.Inventory.Contracts;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Ordering.Infrastructure;
using Orbit.Modules.Ordering.Infrastructure.Messaging;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Pricing.Contracts;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;

using Testcontainers.PostgreSql;

namespace Orbit.Modules.Ordering.IntegrationTests.Fixtures;

public sealed class ControllableFulfillmentApi : IFulfillmentApi
{
    private readonly Dictionary<Guid, ShipmentDto> _returnShipments = [];

    public void Reset() => _returnShipments.Clear();

    public void MarkReturnReceived(Guid subOrderId, Guid storeId, DateTimeOffset now) =>
        _returnShipments[subOrderId] = new ShipmentDto(
            Guid.CreateVersion7(), subOrderId, storeId, "Return", "ReturnReceived", "BOSTA", "RET-INT-1", now, null, []);

    public Task<ShipmentDto?> GetShipmentBySubOrderIdAsync(Guid subOrderId, CancellationToken cancellationToken)
        => Task.FromResult<ShipmentDto?>(null);

    public Task<ShipmentDto?> GetReturnShipmentBySubOrderIdAsync(Guid subOrderId, CancellationToken cancellationToken)
        => Task.FromResult(_returnShipments.TryGetValue(subOrderId, out ShipmentDto? dto) ? dto : null);

    public Task<PendingShipmentDto?> GetPendingShipmentBySubOrderIdAsync(Guid subOrderId, CancellationToken cancellationToken)
        => Task.FromResult<PendingShipmentDto?>(null);
}

[CollectionDefinition(Name)]
public sealed class OrderingIntegrationSuite : ICollectionFixture<OrderingIntegrationFixture>
{
    public const string Name = "Ordering PostgreSQL Integration";
}

public sealed class MutableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
{
    private long _utcTicks = initialUtcNow.UtcTicks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

    public void SetUtcNow(DateTimeOffset utcNow) => Interlocked.Exchange(ref _utcTicks, utcNow.UtcTicks);

    public void Advance(TimeSpan delta) => Interlocked.Add(ref _utcTicks, delta.Ticks);
}

public sealed class ControllablePricingApi : IPricingApi
{
    private readonly Dictionary<Guid, SkuPriceDto> _prices = [];

    public int GetSkuPricesCallCount { get; private set; }

    public void Reset()
    {
        _prices.Clear();
        GetSkuPricesCallCount = 0;
    }

    public void SetPrice(Guid skuId, Guid storeId, long unitPriceMinorUnits, string currencyCode = "EGP")
    {
        _prices[skuId] = new SkuPriceDto(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            storeId,
            skuId,
            $"SKU-{skuId:N}"[..12],
            unitPriceMinorUnits,
            currencyCode,
            0.14m,
            IsPriced: true,
            DateTimeOffset.UnixEpoch);
    }

    public Task<PriceCartResultDto> PriceCartAsync(PriceCartRequestDto request, CancellationToken cancellationToken)
    {
        List<PriceSnapshotLineDto> lines = [];
        foreach (PriceCartLineRequestDto line in request.Lines)
        {
            if (!_prices.TryGetValue(line.SkuId, out SkuPriceDto? skuPrice))
            {
                return Task.FromResult(new PriceCartResultDto(false, null, "Pricing.SkuNotFound", "SKU not priced.", line.SkuId));
            }

            long gross = skuPrice.UnitPriceMinorUnits * line.Quantity;
            long tax = (long)Math.Round(gross * skuPrice.TaxRate / (1m + skuPrice.TaxRate), MidpointRounding.AwayFromZero);
            lines.Add(new PriceSnapshotLineDto(
                line.SkuId,
                skuPrice.StoreId,
                skuPrice.SkuCode,
                line.Quantity,
                skuPrice.UnitPriceMinorUnits,
                gross,
                0,
                gross,
                skuPrice.TaxRate,
                tax,
                0.10m,
                skuPrice.CurrencyCode));
        }

        List<VendorShippingBreakdownDto> shippings =
        [
            .. lines.Select(l => l.StoreId).Distinct().Select(storeId => new VendorShippingBreakdownDto(storeId, 5_000, "EGP")),
        ];

        long totalNet = lines.Sum(l => l.NetAmountMinorUnits);
        long totalTax = lines.Sum(l => l.TaxAmountMinorUnits);
        long totalShipping = shippings.Sum(s => s.ShippingAmountMinorUnits);

        var snapshot = new PriceSnapshotDto(
            Guid.CreateVersion7(),
            DateTimeOffset.UnixEpoch,
            "EGP",
            lines,
            shippings,
            totalNet,
            0,
            totalNet,
            totalTax,
            totalShipping,
            totalNet + totalShipping);

        return Task.FromResult(new PriceCartResultDto(true, snapshot, null, null, null));
    }

    public Task<SkuPriceDto?> GetSkuPriceAsync(Guid skuId, CancellationToken cancellationToken) =>
        Task.FromResult(_prices.GetValueOrDefault(skuId));

    public Task<IReadOnlyList<SkuPriceDto>> GetSkuPricesAsync(
        IReadOnlyCollection<Guid> skuIds,
        CancellationToken cancellationToken)
    {
        GetSkuPricesCallCount++;
        IReadOnlyList<SkuPriceDto> list =
        [
            .. skuIds
                .Distinct()
                .Where(_prices.ContainsKey)
                .Select(id => _prices[id]),
        ];
        return Task.FromResult(list);
    }
}

public sealed class ControllableIdentityApi : IIdentityApi
{
    public bool IsEmailVerified { get; set; } = true;

    public void Reset() => IsEmailVerified = true;

    public Task<UserProfileDto?> GetUserProfileAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<UserProfileDto?>(null);

    public Task<bool> IsEmailVerifiedAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(IsEmailVerified);

    public Task<bool> IsUserSuspendedAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(false);

    public Task<IReadOnlyList<string>> GetUserRolesAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);
}

public sealed class ControllableInventoryApi(TimeProvider clock) : IInventoryApi
{
    private readonly Lock _sync = new();

    public List<Guid> ReservedIds { get; } = [];

    public List<Guid> ReleasedIds { get; } = [];

    public void Reset()
    {
        lock (_sync)
        {
            ReservedIds.Clear();
            ReleasedIds.Clear();
        }
    }

    public Task<StockItemDto?> GetStockAsync(Guid skuId, CancellationToken cancellationToken) =>
        Task.FromResult<StockItemDto?>(null);

    public Task<IReadOnlyList<StockItemDto>> GetStockBySkuIdsAsync(IReadOnlyCollection<Guid> skuIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<StockItemDto>>([]);

    public Task<ReserveStockResultDto> ReserveStockAsync(ReserveStockRequestDto request, CancellationToken cancellationToken)
    {
        Guid reservationId = Guid.CreateVersion7();
        lock (_sync) { ReservedIds.Add(reservationId); }
        return Task.FromResult(new ReserveStockResultDto(
            true,
            reservationId,
            clock.GetUtcNow().AddMinutes(10),
            null,
            null,
            null));
    }

    public Task<ReservationOperationResultDto> CommitReservationAsync(Guid reservationId, CancellationToken cancellationToken) =>
        Task.FromResult(new ReservationOperationResultDto(true, null, null));

    public Task<ReservationOperationResultDto> ReleaseReservationAsync(Guid reservationId, string reason, CancellationToken cancellationToken)
    {
        lock (_sync) { ReleasedIds.Add(reservationId); }
        return Task.FromResult(new ReservationOperationResultDto(true, null, null));
    }

    public Task<ReservationDto?> GetReservationAsync(Guid reservationId, CancellationToken cancellationToken) =>
        Task.FromResult<ReservationDto?>(null);
}

public sealed class ControllablePaymentsApi : IPaymentsApi
{
    private readonly Lock _sync = new();
    private int _initiateCallCount;

    public List<(Guid PaymentIntentId, string Reason)> Voided { get; } = [];

    public int InitiateCallCount => Volatile.Read(ref _initiateCallCount);

    public Func<CancellationToken, Task>? OnInitiateAsync { get; set; }

    public void Reset()
    {
        lock (_sync) { Voided.Clear(); }
        Interlocked.Exchange(ref _initiateCallCount, 0);
        OnInitiateAsync = null;
    }

    public async Task<InitiatePaymentResultDto> InitiatePaymentAsync(InitiatePaymentRequestDto request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _initiateCallCount);
        if (OnInitiateAsync is { } hook) { await hook(cancellationToken).ConfigureAwait(false); }
        return new InitiatePaymentResultDto(
            true,
            Guid.CreateVersion7(),
            "AuthThenCapture",
            "3ds-live-token",
            "https://paymob.test/3ds/live",
            null,
            null);
    }

    public Task<PaymentOperationResultDto> CapturePaymentAsync(CapturePaymentRequestDto request, CancellationToken cancellationToken) =>
        Task.FromResult(new PaymentOperationResultDto(true, request.PaymentIntentId, "Captured", request.AmountMinorUnits, 0, null, null));

    public Task<PaymentOperationResultDto> VoidAuthorizationAsync(VoidAuthorizationRequestDto request, CancellationToken cancellationToken)
    {
        lock (_sync) { Voided.Add((request.PaymentIntentId, request.Reason)); }
        return Task.FromResult(new PaymentOperationResultDto(true, request.PaymentIntentId, "Voided", 0, 0, null, null));
    }

    public Task<PaymentOperationResultDto> RefundPaymentAsync(RefundPaymentRequestDto request, CancellationToken cancellationToken) =>
        Task.FromResult(new PaymentOperationResultDto(true, request.PaymentIntentId, "Refunded", 0, request.AmountMinorUnits, null, null));

    public Task<PaymentIntentDto?> GetPaymentIntentAsync(Guid paymentIntentId, CancellationToken cancellationToken) =>
        Task.FromResult<PaymentIntentDto?>(null);

    public Task<VendorBalanceDto?> GetVendorBalanceAsync(Guid vendorId, string currencyCode, CancellationToken cancellationToken) =>
        Task.FromResult<VendorBalanceDto?>(null);

    public Task<TrialBalanceDto> GetTrialBalanceAsync(DateTimeOffset asOfUtc, string currencyCode, CancellationToken cancellationToken) =>
        Task.FromResult(new TrialBalanceDto(asOfUtc, currencyCode, 0, 0, []));

    public Task<ResolvedCommissionRateDto> ResolveCommissionRateAsync(
        ResolveCommissionRateRequestDto request,
        CancellationToken cancellationToken) =>
        Task.FromResult(new ResolvedCommissionRateDto(
            request.VendorId,
            request.CategoryId,
            EffectiveRate: 0.10m,
            CategoryBaseRate: 0.10m,
            TierReductionRate: 0m,
            PlanReductionRate: 0m,
            GlobalFloorRate: 0.03m,
            MinItemFeeMinorUnits: 0L,
            CurrencyCode: "EGP"));

    public Task<IReadOnlyList<ResolvedCommissionRateDto>> ResolveCommissionRatesAsync(
        IReadOnlyList<ResolveCommissionRateRequestDto> requests,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ResolvedCommissionRateDto>>(
        [
            .. requests.Select(static r => new ResolvedCommissionRateDto(
                r.VendorId,
                r.CategoryId,
                EffectiveRate: 0.10m,
                CategoryBaseRate: 0.10m,
                TierReductionRate: 0m,
                PlanReductionRate: 0m,
                GlobalFloorRate: 0.03m,
                MinItemFeeMinorUnits: 0L,
                CurrencyCode: "EGP")),
        ]);
}

public sealed class ControllableVendorsApi : IVendorsApi
{
    private readonly Lock _sync = new();
    private readonly HashSet<(Guid StoreId, Guid UserId)> _members = [];

    public void Reset()
    {
        lock (_sync)
        {
            _members.Clear();
        }
    }

    public void AddMember(Guid storeId, Guid userId)
    {
        lock (_sync)
        {
            _members.Add((storeId, userId));
        }
    }

    public Task<StoreDto?> GetStoreAsync(Guid storeId, CancellationToken cancellationToken) =>
        Task.FromResult<StoreDto?>(null);

    public Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken cancellationToken) =>
        Task.FromResult(true);

    public Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            return Task.FromResult(_members.Contains((storeId, userId)));
        }
    }
}

public sealed class OrderingIntegrationFixture : IAsyncLifetime
{
    public static readonly DateTimeOffset BaseUtcNow = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18-alpine")
        .WithDatabase("orbit_ordering_test")
        .WithUsername("orbit_admin")
        .WithPassword("orbit_admin_pass")
        .Build();

    private ServiceProvider? _serviceProvider;
    private NpgsqlDataSource? _dataSource;

    public OrderingIntegrationFixture()
    {
        InventoryApi = new ControllableInventoryApi(Clock);
    }

    public MutableTimeProvider Clock { get; } = new(BaseUtcNow);

    public ControllablePricingApi PricingApi { get; } = new();

    public ControllableIdentityApi IdentityApi { get; } = new();

    public ControllableInventoryApi InventoryApi { get; }

    public ControllablePaymentsApi PaymentsApi { get; } = new();

    public ControllableVendorsApi VendorsApi { get; } = new();

    public ControllableFulfillmentApi FulfillmentApi { get; } = new();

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
        services.AddSingleton<IPricingApi>(PricingApi);
        services.AddSingleton<IIdentityApi>(IdentityApi);
        services.AddSingleton<IInventoryApi>(InventoryApi);
        services.AddSingleton<IPaymentsApi>(PaymentsApi);
        services.AddSingleton<IVendorsApi>(VendorsApi);
        services.AddSingleton<IFulfillmentApi>(FulfillmentApi);
        services.AddOrbitPersistence();
        services.AddOrderingModule(cs);
        services.AddOrderingConsumers();
        _serviceProvider = services.BuildServiceProvider();

        Type dbContextType = typeof(OrderingModule).Assembly.GetType(
            "Orbit.Modules.Ordering.Infrastructure.Persistence.OrderingDbContext", throwOnError: true)!;
        await using AsyncServiceScope scope = _serviceProvider.CreateAsyncScope();
        await ((DbContext)scope.ServiceProvider.GetRequiredService(dbContextType)).Database.MigrateAsync(ct).ConfigureAwait(false);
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

    public async Task ResetDatabaseAsync(CancellationToken ct)
    {
        Clock.SetUtcNow(BaseUtcNow);
        PricingApi.Reset();
        IdentityApi.Reset();
        InventoryApi.Reset();
        PaymentsApi.Reset();
        VendorsApi.Reset();
        FulfillmentApi.Reset();
        await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(
            "TRUNCATE TABLE ordering.cart_items, ordering.carts, ordering.return_requests, ordering.order_lines, ordering.sub_orders, ordering.order_groups, ordering.vendor_store_statuses, ordering.outbox_messages, ordering.inbox_messages, ordering.idempotency_records;",
            cancellationToken: ct)).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> GetOutboxEventTypesAsync(CancellationToken ct)
    {
        await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        IEnumerable<string> types = await conn.QueryAsync<string>(new CommandDefinition(
            "SELECT type FROM ordering.outbox_messages ORDER BY occurred_at, event_id;",
            cancellationToken: ct)).ConfigureAwait(false);
        return [.. types];
    }

    public async Task<string?> GetCartStatusAsync(Guid cartId, CancellationToken ct)
    {
        await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        return await conn.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT status FROM ordering.carts WHERE id = @CartId;",
            new { CartId = cartId },
            cancellationToken: ct)).ConfigureAwait(false);
    }

    public async Task<int> GetIdempotencyRecordCountAsync(CancellationToken ct)
    {
        await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM ordering.idempotency_records;",
            cancellationToken: ct)).ConfigureAwait(false);
    }
}
