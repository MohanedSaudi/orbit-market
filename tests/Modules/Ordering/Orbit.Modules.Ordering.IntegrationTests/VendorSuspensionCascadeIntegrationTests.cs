using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

using Dapper;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Security;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Catalog.Infrastructure;
using Orbit.Modules.Catalog.Presentation;
using Orbit.Modules.Identity.Contracts;
using Orbit.Modules.Inventory.Contracts;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Inventory.Infrastructure;
using Orbit.Modules.Inventory.Presentation;
using Orbit.Modules.Ordering.Application.Carts.AddCartItem;
using Orbit.Modules.Ordering.Application.Checkout.StartCheckout;
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Application.Orders.ConfirmSubOrder;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Infrastructure;
using Orbit.Modules.Ordering.Infrastructure.Messaging;
using Orbit.Modules.Ordering.IntegrationTests.Fixtures;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Infrastructure;
using Orbit.Modules.Payments.Presentation;
using Orbit.Modules.Pricing.Contracts;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

using Testcontainers.PostgreSql;

namespace Orbit.Modules.Ordering.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class VendorSuspensionCascadeIntegrationTests : IAsyncLifetime
{
    private const string WebhookSecret = "test-webhook-secret";
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);
    private static readonly DateTimeOffset BaseUtcNow = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18-alpine")
        .WithDatabase("orbit_cascade_test")
        .WithUsername("orbit_admin")
        .WithPassword("orbit_admin_pass")
        .Build();

    private string _connectionString = string.Empty;
    private NpgsqlDataSource? _dataSource;

    private readonly MutableTimeProvider _clock = new(BaseUtcNow);
    private readonly CascadeVendorsApi _vendorsApi = new();
    private readonly ControllablePricingApi _pricingApi = new();
    private readonly ControllableIdentityApi _identityApi = new();

    private WebApplication? _catalogHost;
    private WebApplication? _inventoryHost;
    private WebApplication? _paymentsHost;
    private ServiceProvider? _orderingServices;

    public async ValueTask InitializeAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await _postgres.StartAsync(ct).ConfigureAwait(false);

        _connectionString = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString())
        {
            MaxPoolSize = 50,
            Timeout = 30,
        }.ConnectionString;
        _dataSource = NpgsqlDataSource.Create(_connectionString);

        _catalogHost = await BuildModuleHostAsync(
            services =>
            {
                services.AddCatalogAuthorization();
                services.AddCatalogModule(_connectionString);
            },
            app => app.MapCatalogEndpoints(),
            typeof(CatalogModule).Assembly.GetType("Orbit.Modules.Catalog.Infrastructure.Persistence.CatalogDbContext", throwOnError: true)!,
            ct).ConfigureAwait(false);

        _inventoryHost = await BuildModuleHostAsync(
            services =>
            {
                services.AddAuthorizationBuilder()
                    .AddPolicy(InventoryPolicies.Authenticated, policy => policy.RequireAuthenticatedUser());
                services.AddInventoryModule(_connectionString);
            },
            app => app.MapInventoryEndpoints(),
            typeof(InventoryModule).Assembly.GetType("Orbit.Modules.Inventory.Infrastructure.Persistence.InventoryDbContext", throwOnError: true)!,
            ct).ConfigureAwait(false);

        IConfiguration paymentsConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Payments:Paymob:WebhookHmacSecret"] = WebhookSecret,
            })
            .Build();

        _paymentsHost = await BuildModuleHostAsync(
            services =>
            {
                services.AddSingleton<IAuthorizationHandler, TestStepUpMfaHandler>();
                services.AddPaymentsAuthorization(paymentsConfig);
                services.AddPaymentsModule(_connectionString, paymentsConfig);
                services.AddScoped<IOrderingApi>(_ => _orderingServices!.GetRequiredService<IOrderingApi>());
            },
            app => app.MapPaymentsEndpoints(),
            typeof(PaymentsModule).Assembly.GetType("Orbit.Modules.Payments.Infrastructure.Persistence.PaymentsDbContext", throwOnError: true)!,
            ct).ConfigureAwait(false);

        ServiceCollection orderingCollection = new();
        orderingCollection.AddLogging();
        orderingCollection.AddSingleton<TimeProvider>(_clock);
        orderingCollection.AddSingleton<IPricingApi>(_pricingApi);
        orderingCollection.AddSingleton<IIdentityApi>(_identityApi);
        orderingCollection.AddSingleton<IInventoryApi>(_ => _inventoryHost!.Services.GetRequiredService<IInventoryApi>());
        orderingCollection.AddSingleton<IPaymentsApi>(_ => _paymentsHost!.Services.GetRequiredService<IPaymentsApi>());
        orderingCollection.AddSingleton<IVendorsApi>(_vendorsApi);
        orderingCollection.AddOrbitPersistence();
        orderingCollection.AddOrderingModule(_connectionString);
        orderingCollection.AddOrderingConsumers();
        _orderingServices = orderingCollection.BuildServiceProvider();

        Type orderingDbContextType = typeof(OrderingModule).Assembly.GetType(
            "Orbit.Modules.Ordering.Infrastructure.Persistence.OrderingDbContext", throwOnError: true)!;
        await using AsyncServiceScope orderingScope = _orderingServices.CreateAsyncScope();
        await ((DbContext)orderingScope.ServiceProvider.GetRequiredService(orderingDbContextType))
            .Database.MigrateAsync(ct)
            .ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_orderingServices is not null)
        {
            await _orderingServices.DisposeAsync().ConfigureAwait(false);
        }

        if (_paymentsHost is not null)
        {
            await _paymentsHost.DisposeAsync().ConfigureAwait(false);
        }

        if (_inventoryHost is not null)
        {
            await _inventoryHost.DisposeAsync().ConfigureAwait(false);
        }

        if (_catalogHost is not null)
        {
            await _catalogHost.DisposeAsync().ConfigureAwait(false);
        }

        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task VendorSuspended_CascadesAcrossAllFourModules_AndVendorReinstatedReversesEligibleHolds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        Guid adminId = Guid.CreateVersion7();
        Guid suspendedOwnerId = Guid.CreateVersion7();
        Guid healthyOwnerId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();
        Guid suspendedStoreId = Guid.CreateVersion7();
        Guid healthyStoreId = Guid.CreateVersion7();

        _vendorsApi.RegisterStore(suspendedStoreId, "Suspended Store", suspendedOwnerId, isActive: true);
        _vendorsApi.RegisterStore(healthyStoreId, "Healthy Store", healthyOwnerId, isActive: true);

        // 1. Seed Catalog products & publish both stores' listings.
        HttpClient catalogClient = _catalogHost!.GetTestClient();
        CategoryDto category = await CreateCategoryAsync(catalogClient, adminId, $"electronics-{Guid.NewGuid():N}", ct);

        ProductSummaryDto suspendedProduct = await CreateSubmitAndApproveProductAsync(
            catalogClient, suspendedStoreId, suspendedOwnerId, adminId, category.Id,
            $"susp-prod-{Guid.NewGuid():N}", $"SKU-S-{Guid.NewGuid():N}"[..16], ct);
        ProductSummaryDto healthyProduct = await CreateSubmitAndApproveProductAsync(
            catalogClient, healthyStoreId, healthyOwnerId, adminId, category.Id,
            $"hlth-prod-{Guid.NewGuid():N}", $"SKU-H-{Guid.NewGuid():N}"[..16], ct);

        Guid suspendedSkuId = suspendedProduct.Variants[0].VariantId;
        Guid healthySkuId = healthyProduct.Variants[0].VariantId;

        // 2. Deliver ProductPublished to Inventory and adjust initial stock to 10 units each.
        await DeliverOutboxEventsAsync<ProductPublishedIntegrationEvent>(
            "catalog",
            "catalog.product-published",
            _inventoryHost!.Services,
            typeof(InventoryModule).Assembly.GetType("Orbit.Modules.Inventory.Infrastructure.Persistence.InventoryDbContext", throwOnError: true)!,
            ct);

        HttpClient inventoryClient = _inventoryHost.GetTestClient();
        await AdjustStockToAsync(inventoryClient, suspendedSkuId, suspendedOwnerId, 10, ct);
        await AdjustStockToAsync(inventoryClient, healthySkuId, healthyOwnerId, 10, ct);

        // 3. Seed Payments: register bank accounts, advance past 72h cooling-off, and settle one order per vendor into VendorPayable.
        HttpClient paymentsClient = _paymentsHost!.GetTestClient();
        await RegisterBankAccountAsync(paymentsClient, suspendedStoreId, suspendedOwnerId, "EG380019000500000000263180002", ct);
        await RegisterBankAccountAsync(paymentsClient, healthyStoreId, healthyOwnerId, "EG380019000500000000263180002", ct);
        _clock.Advance(TimeSpan.FromDays(4));

        _pricingApi.SetPrice(suspendedSkuId, suspendedStoreId, 10_000);
        _pricingApi.SetPrice(healthySkuId, healthyStoreId, 10_000);

        SubOrder placedSubOrder = await SeedSubOrderAsync(buyerId, suspendedStoreId, suspendedSkuId, 10_000, SubOrderStatus.Placed, ct);
        SubOrder shippedSubOrder = await SeedSubOrderAsync(buyerId, suspendedStoreId, suspendedSkuId, 10_000, SubOrderStatus.Shipped, ct);
        SubOrder healthySubOrder = await SeedSubOrderAsync(buyerId, healthyStoreId, healthySkuId, 10_000, SubOrderStatus.Placed, ct);

        await SeedCapturedPaymentAndSettleEscrowAsync(placedSubOrder, settleEscrow: true, ct);
        await SeedCapturedPaymentAndSettleEscrowAsync(shippedSubOrder, settleEscrow: false, ct);
        await SeedCapturedPaymentAndSettleEscrowAsync(healthySubOrder, settleEscrow: true, ct);

        // Sanity check before suspension: payout export includes both stores, reservation succeeds.
        ExportCheck preSuspensionExport = await ExportPayoutsCsvAsync(paymentsClient, adminId, ct);
        Assert.Equal(2, preSuspensionExport.EligibleCount);
        Assert.Contains(suspendedStoreId.ToString("D"), preSuspensionExport.Csv, StringComparison.Ordinal);

        // 4. ACT: Admin suspends the vendor -> broadcast VendorSuspended across Catalog, Inventory, Payments, and Ordering.
        _vendorsApi.SetActive(suspendedStoreId, false);
        VendorSuspendedIntegrationEvent suspendedEvent = new(
            Guid.CreateVersion7(),
            _clock.GetUtcNow(),
            suspendedStoreId,
            "Policy compliance violation");

        await DispatchIntegrationEventAsync(suspendedEvent, "vendors.vendor-suspended", aggregateVersion: 10, _catalogHost!.Services,
            typeof(CatalogModule).Assembly.GetType("Orbit.Modules.Catalog.Infrastructure.Persistence.CatalogDbContext", throwOnError: true)!, ct);
        await DeliverOutboxEventsAsync<ProductUnpublishedIntegrationEvent>(
            "catalog",
            "catalog.product-unpublished",
            _inventoryHost.Services,
            typeof(InventoryModule).Assembly.GetType("Orbit.Modules.Inventory.Infrastructure.Persistence.InventoryDbContext", throwOnError: true)!,
            ct);
        await DispatchIntegrationEventAsync(suspendedEvent, "vendors.vendor-suspended", aggregateVersion: 10, _inventoryHost.Services,
            typeof(InventoryModule).Assembly.GetType("Orbit.Modules.Inventory.Infrastructure.Persistence.InventoryDbContext", throwOnError: true)!, ct);
        await DispatchIntegrationEventAsync(suspendedEvent, "vendors.vendor-suspended", aggregateVersion: 10, _paymentsHost!.Services,
            typeof(PaymentsModule).Assembly.GetType("Orbit.Modules.Payments.Infrastructure.Persistence.PaymentsDbContext", throwOnError: true)!, ct);
        await DispatchIntegrationEventAsync(suspendedEvent, "vendors.vendor-suspended", aggregateVersion: 10, _orderingServices!,
            typeof(OrderingModule).Assembly.GetType("Orbit.Modules.Ordering.Infrastructure.Persistence.OrderingDbContext", throwOnError: true)!, ct);

        // ASSERT (a): Catalog hid listings.
        await using (NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct))
        {
            bool catalogStoreActive = await conn.QuerySingleAsync<bool>(
                """SELECT is_active FROM "catalog".store_summaries WHERE id = @StoreId;""",
                new { StoreId = suspendedStoreId });
            string suspendedProdStatus = await conn.QuerySingleAsync<string>(
                """SELECT status FROM "catalog".products WHERE id = @Id;""",
                new { Id = suspendedProduct.ProductId });
            string healthyProdStatus = await conn.QuerySingleAsync<string>(
                """SELECT status FROM "catalog".products WHERE id = @Id;""",
                new { Id = healthyProduct.ProductId });
            Assert.False(catalogStoreActive);
            Assert.Equal("Unpublished", suspendedProdStatus);
            Assert.Equal("Published", healthyProdStatus);
        }

        // ASSERT (a): Inventory blocks new reservations for suspended store, allows healthy store.
        await using (AsyncServiceScope invScope = _inventoryHost.Services.CreateAsyncScope())
        {
            IInventoryApi inventoryApi = invScope.ServiceProvider.GetRequiredService<IInventoryApi>();
            ReserveStockResultDto blockedReserve = await inventoryApi.ReserveStockAsync(
                new ReserveStockRequestDto(Guid.CreateVersion7(), buyerId, [new ReserveStockLineRequestDto(suspendedSkuId, 1)]),
                ct);
            Assert.False(blockedReserve.Succeeded);
            Assert.Equal("Inventory.Stock.Inactive", blockedReserve.ErrorCode);

            ReserveStockResultDto healthyReserve = await inventoryApi.ReserveStockAsync(
                new ReserveStockRequestDto(Guid.CreateVersion7(), buyerId, [new ReserveStockLineRequestDto(healthySkuId, 1)]),
                ct);
            Assert.True(healthyReserve.Succeeded);
            await inventoryApi.ReleaseReservationAsync(healthyReserve.ReservationId!.Value, "TestCleanup", ct);
        }

        // ASSERT (a): Payments holds payouts and escrow releases for suspended store.
        ExportCheck suspendedExport = await ExportPayoutsCsvAsync(paymentsClient, adminId, ct);
        Assert.Equal(1, suspendedExport.EligibleCount);
        Assert.DoesNotContain(suspendedStoreId.ToString("D"), suspendedExport.Csv, StringComparison.Ordinal);
        Assert.Contains(healthyStoreId.ToString("D"), suspendedExport.Csv, StringComparison.Ordinal);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DispatchIntegrationEventAsync(
                new ReturnWindowClosedIntegrationEvent(
                    Guid.CreateVersion7(),
                    _clock.GetUtcNow(),
                    shippedSubOrder.Id.Value,
                    shippedSubOrder.OrderGroupId.Value,
                    suspendedStoreId,
                    shippedSubOrder.Total.MinorUnits,
                    "EGP"),
                OrderingEventTypes.ReturnWindowClosed,
                aggregateVersion: 1,
                _paymentsHost.Services,
                typeof(PaymentsModule).Assembly.GetType("Orbit.Modules.Payments.Infrastructure.Persistence.PaymentsDbContext", throwOnError: true)!,
                ct));

        // ASSERT (a): Ordering blocks new checkout & flags unshipped open order (leaving Shipped order & healthy store untouched).
        await using (AsyncServiceScope ordScope = _orderingServices!.CreateAsyncScope())
        {
            IDispatcher dispatcher = ordScope.ServiceProvider.GetRequiredService<IDispatcher>();
            Result addCart = await dispatcher.SendAsync(new AddCartItemCommand(buyerId, GuestToken: null, suspendedSkuId, suspendedStoreId, 1), ct);
            Assert.True(addCart.IsSuccess);

            Result<StartCheckoutResponse> checkoutBlocked = await dispatcher.SendAsync(
                new StartCheckoutCommand(
                    buyerId,
                    EmailVerifiedClaim: true,
                    IdempotencyKey: "susp-checkout-1",
                    PaymentMethod: "Card",
                    new StartCheckoutAddressInput("Buyer", "+201001234567", "14 Maadi", null, "Cairo", "EG-C")),
                ct);
            Assert.True(checkoutBlocked.IsFailure);
            Assert.Equal("Checkout.VendorSuspended", checkoutBlocked.Error.Code);

            Result<SubOrderTransitionResponse> confirmBlocked = await dispatcher.SendAsync(
                new ConfirmSubOrderCommand(placedSubOrder.Id.Value, suspendedOwnerId),
                ct);
            Assert.True(confirmBlocked.IsFailure);
            Assert.Equal("SubOrder.FlaggedForReview", confirmBlocked.Error.Code);
        }

        await using (NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct))
        {
            bool placedFlagged = await conn.QuerySingleAsync<bool>(
                """SELECT is_flagged_for_review FROM "ordering".sub_orders WHERE id = @Id;""",
                new { Id = placedSubOrder.Id.Value });
            bool shippedFlagged = await conn.QuerySingleAsync<bool>(
                """SELECT is_flagged_for_review FROM "ordering".sub_orders WHERE id = @Id;""",
                new { Id = shippedSubOrder.Id.Value });
            bool healthyFlagged = await conn.QuerySingleAsync<bool>(
                """SELECT is_flagged_for_review FROM "ordering".sub_orders WHERE id = @Id;""",
                new { Id = healthySubOrder.Id.Value });

            Assert.True(placedFlagged);
            Assert.False(shippedFlagged);
            Assert.False(healthyFlagged);
        }

        // 5. ACT: Admin reinstates the vendor -> broadcast VendorReinstated across Catalog, Inventory, Payments, and Ordering.
        _vendorsApi.SetActive(suspendedStoreId, true);
        VendorReinstatedIntegrationEvent reinstatedEvent = new(
            Guid.CreateVersion7(),
            _clock.GetUtcNow(),
            suspendedStoreId);

        await DispatchIntegrationEventAsync(reinstatedEvent, "vendors.vendor-reinstated", aggregateVersion: 20, _catalogHost.Services,
            typeof(CatalogModule).Assembly.GetType("Orbit.Modules.Catalog.Infrastructure.Persistence.CatalogDbContext", throwOnError: true)!, ct);
        await DispatchIntegrationEventAsync(reinstatedEvent, "vendors.vendor-reinstated", aggregateVersion: 20, _inventoryHost.Services,
            typeof(InventoryModule).Assembly.GetType("Orbit.Modules.Inventory.Infrastructure.Persistence.InventoryDbContext", throwOnError: true)!, ct);
        await DispatchIntegrationEventAsync(reinstatedEvent, "vendors.vendor-reinstated", aggregateVersion: 20, _paymentsHost.Services,
            typeof(PaymentsModule).Assembly.GetType("Orbit.Modules.Payments.Infrastructure.Persistence.PaymentsDbContext", throwOnError: true)!, ct);
        await DispatchIntegrationEventAsync(reinstatedEvent, "vendors.vendor-reinstated", aggregateVersion: 20, _orderingServices!,
            typeof(OrderingModule).Assembly.GetType("Orbit.Modules.Ordering.Infrastructure.Persistence.OrderingDbContext", throwOnError: true)!, ct);

        // ASSERT (b): Catalog store summary is active again; Inventory warehouse is active again (and republishing restores reservation).
        await using (NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct))
        {
            bool catalogStoreActive = await conn.QuerySingleAsync<bool>(
                """SELECT is_active FROM "catalog".store_summaries WHERE id = @StoreId;""",
                new { StoreId = suspendedStoreId });
            bool warehouseActive = await conn.QuerySingleAsync<bool>(
                """SELECT is_active FROM "inventory".warehouses WHERE store_id = @StoreId;""",
                new { StoreId = suspendedStoreId });
            bool placedFlaggedAfter = await conn.QuerySingleAsync<bool>(
                """SELECT is_flagged_for_review FROM "ordering".sub_orders WHERE id = @Id;""",
                new { Id = placedSubOrder.Id.Value });
            bool payoutHeldAfter = await conn.QuerySingleAsync<bool>(
                """SELECT is_held FROM "payments".vendor_payout_holds WHERE vendor_id = @VendorId;""",
                new { VendorId = suspendedStoreId });

            Assert.True(catalogStoreActive);
            Assert.True(warehouseActive);
            Assert.False(placedFlaggedAfter);
            Assert.False(payoutHeldAfter);
        }

        // Vendor republishes product -> Inventory reactivates SKU -> reservation succeeds again.
        await SubmitAndApproveProductAsync(catalogClient, suspendedProduct.ProductId, suspendedOwnerId, adminId, ct);
        await DeliverOutboxEventsAsync<ProductPublishedIntegrationEvent>(
            "catalog",
            "catalog.product-published",
            _inventoryHost.Services,
            typeof(InventoryModule).Assembly.GetType("Orbit.Modules.Inventory.Infrastructure.Persistence.InventoryDbContext", throwOnError: true)!,
            ct);

        await using (AsyncServiceScope invScope = _inventoryHost.Services.CreateAsyncScope())
        {
            IInventoryApi inventoryApi = invScope.ServiceProvider.GetRequiredService<IInventoryApi>();
            ReserveStockResultDto resumedReserve = await inventoryApi.ReserveStockAsync(
                new ReserveStockRequestDto(Guid.CreateVersion7(), buyerId, [new ReserveStockLineRequestDto(suspendedSkuId, 1)]),
                ct);
            Assert.True(resumedReserve.Succeeded);
            await inventoryApi.ReleaseReservationAsync(resumedReserve.ReservationId!.Value, "TestCleanup", ct);
        }

        // Payments resumes payouts for reinstated store.
        ExportCheck reinstatedExport = await ExportPayoutsCsvAsync(paymentsClient, adminId, ct);
        Assert.Equal(2, reinstatedExport.EligibleCount);
        Assert.Contains(suspendedStoreId.ToString("D"), reinstatedExport.Csv, StringComparison.Ordinal);

        // Ordering allows confirming the previously flagged order and placing a new checkout.
        await using (AsyncServiceScope ordScope = _orderingServices!.CreateAsyncScope())
        {
            IDispatcher dispatcher = ordScope.ServiceProvider.GetRequiredService<IDispatcher>();
            Result<SubOrderTransitionResponse> confirmResumed = await dispatcher.SendAsync(
                new ConfirmSubOrderCommand(placedSubOrder.Id.Value, suspendedOwnerId),
                ct);
            Assert.True(confirmResumed.IsSuccess);

            Result<StartCheckoutResponse> checkoutResumed = await dispatcher.SendAsync(
                new StartCheckoutCommand(
                    buyerId,
                    EmailVerifiedClaim: true,
                    IdempotencyKey: "reinstated-checkout-1",
                    PaymentMethod: "Card",
                    new StartCheckoutAddressInput("Buyer", "+201001234567", "14 Maadi", null, "Cairo", "EG-C")),
                ct);
            Assert.True(checkoutResumed.IsSuccess);
        }
    }

    private async Task<WebApplication> BuildModuleHostAsync(
        Action<IServiceCollection> configureServices,
        Action<WebApplication> mapEndpoints,
        Type dbContextType,
        CancellationToken ct)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddLogging();
        builder.Services.AddSingleton<TimeProvider>(_clock);
        builder.Services.AddSingleton<IVendorsApi>(_vendorsApi);
        builder.Services.AddOrbitPersistence();
        builder.Services.AddAuthentication("Test")
            .AddScheme<AuthenticationSchemeOptions, TestHeaderAuthHandler>("Test", _ => { });
        builder.Services.AddAuthorization();
        configureServices(builder.Services);

        WebApplication app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        mapEndpoints(app);
        await app.StartAsync(ct).ConfigureAwait(false);

        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        await ((DbContext)scope.ServiceProvider.GetRequiredService(dbContextType))
            .Database.MigrateAsync(ct)
            .ConfigureAwait(false);

        return app;
    }

    private async Task<SubOrder> SeedSubOrderAsync(
        Guid buyerId,
        Guid storeId,
        Guid skuId,
        long unitPriceMinorUnits,
        SubOrderStatus targetStatus,
        CancellationToken ct)
    {
        await using AsyncServiceScope scope = _orderingServices!.CreateAsyncScope();
        IOrderGroupRepository groupRepo = scope.ServiceProvider.GetRequiredService<IOrderGroupRepository>();
        ISubOrderRepository subOrderRepo = scope.ServiceProvider.GetRequiredService<ISubOrderRepository>();
        Type dbContextType = typeof(OrderingModule).Assembly.GetType(
            "Orbit.Modules.Ordering.Infrastructure.Persistence.OrderingDbContext", throwOnError: true)!;
        DbContext db = (DbContext)scope.ServiceProvider.GetRequiredService(dbContextType);

        Address address = Address.Create("Buyer", "+201001234567", "14 Maadi", null, "Cairo", "EG-C", "11728", "EG").Value;
        PriceSnapshot snapshot = PriceSnapshot.CreateFromAmounts(
            Money.FromMinorUnits(unitPriceMinorUnits, Currency.Egp).Value,
            Money.FromMinorUnits(unitPriceMinorUnits, Currency.Egp).Value,
            Money.Zero(Currency.Egp),
            Money.FromMinorUnits(unitPriceMinorUnits, Currency.Egp).Value,
            0.14m,
            Money.FromMinorUnits(1_228, Currency.Egp).Value,
            0.10m,
            _clock.GetUtcNow()).Value;

        OrderGroup group = OrderGroup.Start(
            buyerId,
            Modules.Ordering.Domain.Carts.CartId.New(_clock),
            address,
            $"seed-{Guid.NewGuid():N}",
            Currency.Egp,
            _clock).Value;
        await groupRepo.AddAsync(group, ct).ConfigureAwait(false);

        SubOrder subOrder = SubOrder.Place(
            group.Id,
            buyerId,
            storeId,
            address,
            Money.FromMinorUnits(5_000, Currency.Egp).Value,
            [new OrderLineInput(storeId, skuId, "SKU-TEST", Quantity.CreatePositive(1).Value, snapshot)],
            _clock).Value;

        if (targetStatus == SubOrderStatus.Shipped)
        {
            subOrder.Confirm(_clock);
            subOrder.Pack(_clock);
            subOrder.MarkShipped(Guid.CreateVersion7(), _clock);
        }

        await subOrderRepo.AddRangeAsync([subOrder], ct).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return subOrder;
    }

    private async Task SeedCapturedPaymentAndSettleEscrowAsync(
        SubOrder subOrder,
        bool settleEscrow,
        CancellationToken ct)
    {
        await using AsyncServiceScope scope = _paymentsHost!.Services.CreateAsyncScope();
        IPaymentsApi paymentsApi = scope.ServiceProvider.GetRequiredService<IPaymentsApi>();

        InitiatePaymentResultDto initiated = await paymentsApi.InitiatePaymentAsync(
            new InitiatePaymentRequestDto(
                subOrder.OrderGroupId.Value,
                subOrder.BuyerId,
                subOrder.Total.MinorUnits,
                "EGP",
                "Card",
                $"seed-pay-{subOrder.OrderGroupId.Value:N}"),
            ct).ConfigureAwait(false);
        Assert.True(initiated.Succeeded);

        string rawWebhook = JsonSerializer.Serialize(new
        {
            event_id = $"evt-{subOrder.Id.Value:N}",
            type = "captured",
            occurred_at = _clock.GetUtcNow().ToString("O", CultureInfo.InvariantCulture),
            obj = new
            {
                id = $"tx-{subOrder.Id.Value:N}",
                special_reference = initiated.PaymentIntentId!.Value.ToString("D"),
                amount_cents = subOrder.Total.MinorUnits,
                currency = "EGP",
            },
        });
        string ts = _clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        byte[] sigBytes = HMACSHA512.HashData(
            Encoding.UTF8.GetBytes(WebhookSecret),
            Encoding.UTF8.GetBytes($"{ts}.{rawWebhook}"));
        string sig = "sha512=" + Convert.ToHexStringLower(sigBytes);

        HttpClient paymentsClient = _paymentsHost.GetTestClient();
        HttpRequestMessage webhookReq = new(HttpMethod.Post, "/api/v1/payments/webhooks/provider")
        {
            Content = new StringContent(rawWebhook, Encoding.UTF8, "application/json"),
        };
        webhookReq.Headers.Add("X-Paymob-Timestamp", ts);
        webhookReq.Headers.Add("X-Paymob-Signature", sig);
        using HttpResponseMessage webhookResp = await paymentsClient.SendAsync(webhookReq, ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, webhookResp.StatusCode);

        if (!settleEscrow)
        {
            return;
        }

        ReturnWindowClosedIntegrationEvent closedEvent = new(
            Guid.CreateVersion7(),
            _clock.GetUtcNow(),
            subOrder.Id.Value,
            subOrder.OrderGroupId.Value,
            subOrder.StoreId,
            subOrder.Total.MinorUnits,
            "EGP");

        await DispatchIntegrationEventAsync(
            closedEvent,
            OrderingEventTypes.ReturnWindowClosed,
            aggregateVersion: 1,
            _paymentsHost.Services,
            typeof(PaymentsModule).Assembly.GetType("Orbit.Modules.Payments.Infrastructure.Persistence.PaymentsDbContext", throwOnError: true)!,
            ct).ConfigureAwait(false);
    }

    private static async Task DispatchIntegrationEventAsync<TEvent>(
        TEvent payload,
        string eventType,
        long aggregateVersion,
        IServiceProvider serviceProvider,
        Type dbContextType,
        CancellationToken ct)
        where TEvent : class
    {
        await using AsyncServiceScope scope = serviceProvider.CreateAsyncScope();
        IIntegrationEventHandler<TEvent> handler = scope.ServiceProvider.GetRequiredService<IIntegrationEventHandler<TEvent>>();
        ConsumeContext<TEvent> context = new(
            Message: payload,
            EventId: Guid.CreateVersion7(),
            EventType: eventType,
            Version: 1,
            OccurredAt: DateTimeOffset.UtcNow,
            AggregateId: Guid.CreateVersion7().ToString("D"),
            AggregateVersion: aggregateVersion,
            CorrelationId: "cascade-test",
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);

        await handler.HandleAsync(context, ct).ConfigureAwait(false);
        await ((DbContext)scope.ServiceProvider.GetRequiredService(dbContextType)).SaveChangesAsync(ct).ConfigureAwait(false);
    }

    private async Task DeliverOutboxEventsAsync<TEvent>(
        string schema,
        string eventType,
        IServiceProvider targetServices,
        Type targetDbContextType,
        CancellationToken ct)
        where TEvent : class
    {
        await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        IEnumerable<(Guid EventId, string Payload, long AggregateVersion)> rows =
            await conn.QueryAsync<(Guid, string, long)>(
                $"""
                 SELECT event_id, payload, aggregate_version
                 FROM "{schema}".outbox_messages
                 WHERE type = @Type AND processed_at IS NULL
                 ORDER BY occurred_at, event_id;
                 """,
                new { Type = eventType }).ConfigureAwait(false);

        foreach ((Guid eventId, string payloadJson, long aggVersion) in rows)
        {
            TEvent payload = JsonSerializer.Deserialize<TEvent>(payloadJson, WebJson)!;
            await DispatchIntegrationEventAsync(payload, eventType, aggVersion, targetServices, targetDbContextType, ct).ConfigureAwait(false);

            await conn.ExecuteAsync(
                $"""UPDATE "{schema}".outbox_messages SET processed_at = NOW() WHERE event_id = @EventId;""",
                new { EventId = eventId }).ConfigureAwait(false);
        }
    }

    private static async Task<CategoryDto> CreateCategoryAsync(
        HttpClient catalogClient,
        Guid adminId,
        string slug,
        CancellationToken ct)
    {
        HttpRequestMessage req = new(HttpMethod.Post, "/api/v1/catalog/categories")
        {
            Content = JsonContent.Create(new { nameAr = "إلكترونيات", nameEn = "Electronics", slug, parentId = (Guid?)null, attributes = Array.Empty<object>() }),
        };
        req.Headers.Add("X-Test-UserId", adminId.ToString("D"));
        req.Headers.Add("X-Test-Role", "Admin");

        using HttpResponseMessage resp = await catalogClient.SendAsync(req, ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<CategoryDto>(ct).ConfigureAwait(false))!;
    }

    private static async Task<ProductSummaryDto> CreateSubmitAndApproveProductAsync(
        HttpClient catalogClient,
        Guid storeId,
        Guid ownerId,
        Guid adminId,
        Guid categoryId,
        string slug,
        string sku,
        CancellationToken ct)
    {
        HttpRequestMessage createReq = new(HttpMethod.Post, $"/api/v1/catalog/stores/{storeId:D}/products")
        {
            Content = JsonContent.Create(new
            {
                categoryId,
                titleAr = "هاتف",
                titleEn = "Phone",
                slug,
                descriptionAr = "وصف",
                descriptionEn = "Description",
                brand = "Orbit",
                attributes = new Dictionary<string, string>(),
                variants = new[] { new { sku, titleAr = "أسود", titleEn = "Black", attributes = new Dictionary<string, string>() } },
            }),
        };
        createReq.Headers.Add("X-Test-UserId", ownerId.ToString("D"));
        createReq.Headers.Add("X-Test-Role", "VendorOwner");

        using HttpResponseMessage createResp = await catalogClient.SendAsync(createReq, ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        ProductSummaryDto created = (await createResp.Content.ReadFromJsonAsync<ProductSummaryDto>(ct).ConfigureAwait(false))!;

        await SubmitAndApproveProductAsync(catalogClient, created.ProductId, ownerId, adminId, ct).ConfigureAwait(false);
        return created;
    }

    private static async Task SubmitAndApproveProductAsync(
        HttpClient catalogClient,
        Guid productId,
        Guid ownerId,
        Guid adminId,
        CancellationToken ct)
    {
        HttpRequestMessage submitReq = new(HttpMethod.Post, $"/api/v1/catalog/products/{productId:D}/submit");
        submitReq.Headers.Add("X-Test-UserId", ownerId.ToString("D"));
        submitReq.Headers.Add("X-Test-Role", "VendorOwner");
        using HttpResponseMessage submitResp = await catalogClient.SendAsync(submitReq, ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.NoContent, submitResp.StatusCode);

        HttpRequestMessage approveReq = new(HttpMethod.Post, $"/api/v1/catalog/products/{productId:D}/approve");
        approveReq.Headers.Add("X-Test-UserId", adminId.ToString("D"));
        approveReq.Headers.Add("X-Test-Role", "Admin");
        using HttpResponseMessage approveResp = await catalogClient.SendAsync(approveReq, ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.NoContent, approveResp.StatusCode);
    }

    private async Task AdjustStockToAsync(
        HttpClient inventoryClient,
        Guid skuId,
        Guid ownerId,
        int quantity,
        CancellationToken ct)
    {
        await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        Guid stockItemId = await conn.QuerySingleAsync<Guid>(
            """SELECT id FROM "inventory".stock_items WHERE sku_id = @SkuId LIMIT 1;""",
            new { SkuId = skuId }).ConfigureAwait(false);

        HttpRequestMessage req = new(HttpMethod.Post, $"/api/v1/inventory/stock-items/{stockItemId:D}/adjustments")
        {
            Content = JsonContent.Create(new { delta = quantity, reason = "Restock", reference = "seed" }),
        };
        req.Headers.Add("X-Test-UserId", ownerId.ToString("D"));
        req.Headers.Add("X-Test-Role", "VendorOwner");

        using HttpResponseMessage resp = await inventoryClient.SendAsync(req, ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    private async Task RegisterBankAccountAsync(
        HttpClient paymentsClient,
        Guid storeId,
        Guid ownerId,
        string iban,
        CancellationToken ct)
    {
        HttpRequestMessage req = new(HttpMethod.Put, $"/api/v1/payments/vendors/{storeId:D}/bank-details")
        {
            Content = JsonContent.Create(new
            {
                accountHolderName = "Test Vendor",
                bankName = "CIB Egypt",
                iban,
                swiftBic = "CIBEEGCX",
                currencyCode = "EGP",
            }),
        };
        req.Headers.Add("X-Test-UserId", ownerId.ToString("D"));
        req.Headers.Add("X-Test-Role", "VendorOwner");
        req.Headers.Add("X-Test-Acr", "2");
        req.Headers.Add("X-Test-AuthTime", _clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));

        using HttpResponseMessage resp = await paymentsClient.SendAsync(req, ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    private static async Task<ExportCheck> ExportPayoutsCsvAsync(
        HttpClient paymentsClient,
        Guid adminId,
        CancellationToken ct)
    {
        HttpRequestMessage req = new(HttpMethod.Get, "/api/v1/payments/payouts/export?currency=EGP");
        req.Headers.Add("X-Test-UserId", adminId.ToString("D"));
        req.Headers.Add("X-Test-Role", "Admin");

        using HttpResponseMessage resp = await paymentsClient.SendAsync(req, ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        int eligibleCount = int.Parse(resp.Headers.GetValues("X-Payout-Eligible-Count").Single(), CultureInfo.InvariantCulture);
        string csv = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return new ExportCheck(eligibleCount, csv);
    }

    private sealed record ExportCheck(int EligibleCount, string Csv);

    private sealed class CascadeVendorsApi : IVendorsApi
    {
        private readonly Dictionary<Guid, (string Name, Guid OwnerId, bool IsActive)> _stores = [];

        public void RegisterStore(Guid storeId, string name, Guid ownerId, bool isActive) =>
            _stores[storeId] = (name, ownerId, isActive);

        public void SetActive(Guid storeId, bool isActive)
        {
            if (_stores.TryGetValue(storeId, out var existing))
            {
                _stores[storeId] = (existing.Name, existing.OwnerId, isActive);
            }
        }

        public Task<StoreDto?> GetStoreAsync(Guid storeId, CancellationToken cancellationToken) =>
            Task.FromResult(_stores.TryGetValue(storeId, out var s)
                ? new StoreDto(storeId, storeId, s.Name, null, s.IsActive ? "Active" : "Suspended", null, null, null, null, BaseUtcNow)
                : null);

        public Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken cancellationToken) =>
            Task.FromResult(_stores.TryGetValue(storeId, out var s) && s.IsActive);

        public Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(_stores.TryGetValue(storeId, out var s) && s.OwnerId == userId);
    }

    private sealed class TestHeaderAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-Role", out var roleValues))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            string userId = Request.Headers.TryGetValue("X-Test-UserId", out var uidValues)
                ? uidValues.ToString()
                : Guid.CreateVersion7().ToString("D");

            List<Claim> claims =
            [
                new("sub", userId),
                new("user_id", userId),
                new(ClaimTypes.Role, roleValues.ToString()),
            ];

            if (Request.Headers.TryGetValue("X-Test-Acr", out var acrValues))
            {
                claims.Add(new Claim("acr", acrValues.ToString()));
            }

            if (Request.Headers.TryGetValue("X-Test-AuthTime", out var authTimeValues))
            {
                claims.Add(new Claim("auth_time", authTimeValues.ToString()));
            }

            ClaimsIdentity identity = new(claims, "Test");
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), "Test")));
        }
    }

    private sealed class TestStepUpMfaHandler : AuthorizationHandler<StepUpMfaRequirement>
    {
        protected override Task HandleRequirementAsync(
            AuthorizationHandlerContext context,
            StepUpMfaRequirement requirement)
        {
            string? acr = context.User.FindFirst("acr")?.Value;
            if (int.TryParse(acr, CultureInfo.InvariantCulture, out int level) && level >= requirement.MinimumAcr)
            {
                context.Succeed(requirement);
            }

            return Task.CompletedTask;
        }
    }
}
