using System.Security.Claims;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Reporting.AdminDashboard;
using Orbit.Modules.Reporting.FinanceTrialBalance;
using Orbit.Modules.Reporting.Projections;
using Orbit.Modules.Reporting.RebuildProjection;
using Orbit.Modules.Reporting.VendorDashboard;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Reporting.Tests;

public sealed class ReportingSlicesTests
{
    [Fact]
    public async Task VendorDashboard_ReturnsTodaySales_AndPayoutForecast_WithFreshAsOfTimestamp()
    {
        DateTimeOffset now = new(2026, 12, 6, 14, 0, 30, TimeSpan.Zero);
        DateTimeOffset projectedAt = now.AddSeconds(-25);
        DateTimeOffset balanceAsOf = now.AddSeconds(-10);
        DateOnly today = DateOnly.FromDateTime(now.UtcDateTime);
        Guid storeId = Guid.CreateVersion7(now);

        FakeDailyVendorSalesReader salesReader = new(
            [
                new DailyVendorSalesRow(
                    today,
                    storeId,
                    "EGP",
                    CompletedOrderCount: 4,
                    CancelledOrderCount: 1,
                    GrossSalesMinorUnits: 120_000,
                    CancelledMinorUnits: 10_000,
                    CommissionMinorUnits: 12_000,
                    EscrowReleasedMinorUnits: 98_000,
                    LastProjectedAt: projectedAt),
                new DailyVendorSalesRow(
                    today,
                    storeId,
                    "USD",
                    CompletedOrderCount: 1,
                    CancelledOrderCount: 0,
                    GrossSalesMinorUnits: 5_000,
                    CancelledMinorUnits: 0,
                    CommissionMinorUnits: 500,
                    EscrowReleasedMinorUnits: 4_500,
                    LastProjectedAt: projectedAt),
            ],
            now);

        FakePaymentsApi paymentsApi = new()
        {
            VendorBalance = new VendorBalanceDto(storeId, "EGP", 98_000, 32_000, balanceAsOf),
        };

        VendorDashboardHandler handler = new(
            salesReader,
            paymentsApi,
            new FakeTimeProvider(now),
            NullLogger<VendorDashboardHandler>.Instance);

        Result<VendorDashboardResponse> result = await handler.HandleAsync(
            new VendorDashboardRequest(storeId, null, null, "egp"),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        VendorDashboardResponse dashboard = result.Value;
        Assert.Equal(storeId, dashboard.StoreId);
        Assert.Equal("EGP", dashboard.CurrencyCode);
        Assert.Equal(today, dashboard.FromDate);
        Assert.Equal(today, dashboard.ToDate);
        Assert.Equal(4, dashboard.TodaySales.CompletedOrderCount);
        Assert.Equal(120_000, dashboard.TodaySales.GrossSalesMinorUnits);
        Assert.Equal(98_000, dashboard.TodaySales.NetSalesMinorUnits);
        Assert.Equal(98_000, dashboard.PayoutForecast.AvailableForPayoutMinorUnits);
        Assert.Equal(32_000, dashboard.PayoutForecast.PendingEscrowMinorUnits);
        Assert.Equal(130_000, dashboard.PayoutForecast.ProjectedNextPayoutMinorUnits);
        Assert.Equal(projectedAt, dashboard.AsOfUtc);
        Assert.True((now - dashboard.AsOfUtc) <= TimeSpan.FromSeconds(60));
        Assert.True(dashboard.IsFresh);
        Assert.Equal(60, dashboard.MaxStalenessSeconds);
        Assert.Equal(1, paymentsApi.VendorBalanceCallCount);
    }

    [Fact]
    public async Task VendorDashboard_FlagsStaleProjection_WhenOlderThan60Seconds_AndHandlesMissingBalance()
    {
        DateTimeOffset now = new(2026, 12, 6, 14, 5, 0, TimeSpan.Zero);
        DateTimeOffset staleProjectedAt = now.AddSeconds(-61);
        DateOnly today = DateOnly.FromDateTime(now.UtcDateTime);
        Guid storeId = Guid.CreateVersion7(now);

        FakeDailyVendorSalesReader salesReader = new(
            [
                new DailyVendorSalesRow(today, storeId, "EGP", 1, 0, 10_000, 0, 1_000, 9_000, staleProjectedAt),
            ],
            now);

        FakePaymentsApi paymentsApi = new() { VendorBalance = null };

        VendorDashboardHandler handler = new(
            salesReader,
            paymentsApi,
            new FakeTimeProvider(now),
            NullLogger<VendorDashboardHandler>.Instance);

        Result<VendorDashboardResponse> result = await handler.HandleAsync(
            new VendorDashboardRequest(storeId, today, today, "EGP"),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.IsFresh);
        Assert.Equal(staleProjectedAt, result.Value.AsOfUtc);
        Assert.Equal(0, result.Value.PayoutForecast.AvailableForPayoutMinorUnits);
        Assert.Equal(0, result.Value.PayoutForecast.PendingEscrowMinorUnits);
        Assert.Equal(0, result.Value.PayoutForecast.ProjectedNextPayoutMinorUnits);
    }

    [Fact]
    public async Task VendorDashboard_Validator_RejectsInvalidStoreCurrencyAndDateRange()
    {
        VendorDashboardValidator validator = new();
        DateOnly d1 = new(2026, 12, 6);
        DateOnly d0 = new(2026, 12, 5);

        FluentValidation.Results.ValidationResult invalid = await validator.ValidateAsync(
            new VendorDashboardRequest(Guid.Empty, d1, d0, "ZZZ"),
            TestContext.Current.CancellationToken);

        Assert.False(invalid.IsValid);
        Assert.Contains(invalid.Errors, e => e.PropertyName == nameof(VendorDashboardRequest.StoreId));
        Assert.Contains(invalid.Errors, e => e.PropertyName == nameof(VendorDashboardRequest.CurrencyCode));
        Assert.Contains(invalid.Errors, e => e.PropertyName == nameof(VendorDashboardRequest.ToDate));
    }

    [Fact]
    public async Task VendorDashboardAuthorization_AllowsStoreMemberAndAdmin_AndRejectsCrossStoreIdor()
    {
        Guid storeId = Guid.CreateVersion7();
        Guid otherStoreId = Guid.CreateVersion7();
        Guid vendorUserId = Guid.CreateVersion7();
        Guid adminUserId = Guid.CreateVersion7();

        FakeVendorsApi vendorsApi = new(allowedStoreId: storeId, allowedUserId: vendorUserId);
        ServiceCollection services = new();
        services.AddSingleton<IVendorsApi>(vendorsApi);
        await using ServiceProvider sp = services.BuildServiceProvider();

        ReportingStoreMembershipAuthorizationHandler authHandler = new();
        ReportingStoreMembershipRequirement requirement = new(AllowAdmin: true);

        AuthorizationHandlerContext memberCtx = CreateAuthContext(sp, requirement, vendorUserId, storeId, "VendorOwner");
        await authHandler.HandleAsync(memberCtx);
        Assert.True(memberCtx.HasSucceeded);

        AuthorizationHandlerContext crossStoreCtx = CreateAuthContext(sp, requirement, vendorUserId, otherStoreId, "VendorOwner");
        await authHandler.HandleAsync(crossStoreCtx);
        Assert.False(crossStoreCtx.HasSucceeded);

        AuthorizationHandlerContext adminCtx = CreateAuthContext(sp, requirement, adminUserId, otherStoreId, "Admin");
        await authHandler.HandleAsync(adminCtx);
        Assert.True(adminCtx.HasSucceeded);

        AuthorizationHandlerContext missingUserCtx = CreateAuthContext(sp, requirement, userId: null, storeId, "VendorOwner");
        await authHandler.HandleAsync(missingUserCtx);
        Assert.False(missingUserCtx.HasSucceeded);
    }

    [Fact]
    public async Task AdminDashboard_AggregatesGmvFunnelAndTakeRate_WithFreshnessAndSafeZeroRates()
    {
        DateTimeOffset now = new(2026, 12, 6, 15, 0, 0, TimeSpan.Zero);
        DateOnly today = DateOnly.FromDateTime(now.UtcDateTime);

        FakeGmvReader gmvReader = new(
            [new GmvRow(today, "EGP", 5, 200_000, 180_000, 20_000, now.AddSeconds(-15))],
            now);
        FakeFunnelReader funnelReader = new(
            [new FunnelRow(today, 20, 10, 8, 6, 2, now.AddSeconds(-30))],
            now);
        FakeTakeRateReader takeRateReader = new(
            [new TakeRateRow(today, "EGP", 180_000, 20_000, 18_000, 142_000, now.AddSeconds(-10))],
            now);

        AdminDashboardHandler handler = new(
            gmvReader,
            funnelReader,
            takeRateReader,
            new FakeTimeProvider(now),
            NullLogger<AdminDashboardHandler>.Instance);

        Result<AdminDashboardResponse> result = await handler.HandleAsync(
            new AdminDashboardRequest(today, today, "egp"),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        AdminDashboardResponse admin = result.Value;
        Assert.Equal("EGP", admin.CurrencyCode);
        Assert.Equal(160_000, admin.Gmv.NetGmvMinorUnits);
        Assert.Equal(0.5m, admin.Funnel.CheckoutToOrderRate);
        Assert.Equal(0.8m, admin.Funnel.OrderToCaptureRate);
        Assert.Equal(0.3m, admin.Funnel.CheckoutToCompletedRate);
        Assert.Equal(0.10m, admin.TakeRate.GrossTakeRate);
        Assert.Equal(0.1125m, admin.TakeRate.NetTakeRate);
        Assert.Equal(now.AddSeconds(-30), admin.AsOfUtc);
        Assert.True(admin.IsFresh);
    }

    [Fact]
    public async Task FinanceTrialBalance_DelegatesToIPaymentsApi_AndDetectsImbalance()
    {
        DateTimeOffset now = new(2026, 12, 6, 16, 0, 0, TimeSpan.Zero);
        Guid acct1 = Guid.CreateVersion7(now);
        Guid acct2 = Guid.CreateVersion7(now);

        FakePaymentsApi paymentsApi = new()
        {
            TrialBalance = new TrialBalanceDto(
                now,
                "EGP",
                TotalDebitsMinorUnits: 50_000,
                TotalCreditsMinorUnits: 50_000,
                Lines:
                [
                    new TrialBalanceLineDto(acct1, "1000", "Cash", "Asset", 50_000, 0),
                    new TrialBalanceLineDto(acct2, "2000", "Escrow", "Liability", 0, 50_000),
                ]),
        };

        FinanceTrialBalanceHandler handler = new(
            paymentsApi,
            new FakeTimeProvider(now),
            NullLogger<FinanceTrialBalanceHandler>.Instance);

        Result<FinanceTrialBalanceResponse> ok = await handler.HandleAsync(
            new FinanceTrialBalanceRequest(null, "egp"),
            TestContext.Current.CancellationToken);

        Assert.True(ok.IsSuccess);
        Assert.Equal(1, paymentsApi.TrialBalanceCallCount);
        Assert.Equal(now, paymentsApi.LastTrialBalanceAsOfUtc);
        Assert.Equal("EGP", paymentsApi.LastTrialBalanceCurrency);
        Assert.True(ok.Value.IsBalanced);
        Assert.Equal(2, ok.Value.Lines.Count);

        paymentsApi.TrialBalance = paymentsApi.TrialBalance with { TotalCreditsMinorUnits = 49_000 };
        Result<FinanceTrialBalanceResponse> imbalanced = await handler.HandleAsync(
            new FinanceTrialBalanceRequest(now, "EGP"),
            TestContext.Current.CancellationToken);

        Assert.True(imbalanced.IsFailure);
        Assert.Equal(ErrorType.Failure, imbalanced.Error.Type);
    }

    [Fact]
    public async Task RebuildProjection_ValidatesKnownTargets_AndDelegatesReplay()
    {
        DateTimeOffset now = new(2026, 12, 6, 17, 0, 0, TimeSpan.Zero);
        RebuildProjectionValidator validator = new();

        Assert.True((await validator.ValidateAsync(new RebuildProjectionRequest("all"), TestContext.Current.CancellationToken)).IsValid);
        Assert.True((await validator.ValidateAsync(new RebuildProjectionRequest("daily_vendor_sales"), TestContext.Current.CancellationToken)).IsValid);
        Assert.False((await validator.ValidateAsync(new RebuildProjectionRequest("daily_gmv; DROP TABLE users"), TestContext.Current.CancellationToken)).IsValid);

        FakeProjectionRebuilder rebuilder = new(now);
        RebuildProjectionHandler handler = new(rebuilder, NullLogger<RebuildProjectionHandler>.Instance);

        Result<RebuildProjectionResponse> result = await handler.HandleAsync(
            new RebuildProjectionRequest(" DAILY_GMV "),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal("daily_gmv", rebuilder.LastProjectionName);
        Assert.Equal(12, result.Value.EventsReplayed);
        Assert.Equal(["daily_gmv"], result.Value.RebuiltProjections);
    }

    private static AuthorizationHandlerContext CreateAuthContext(
        IServiceProvider sp,
        ReportingStoreMembershipRequirement requirement,
        Guid? userId,
        Guid storeId,
        string role)
    {
        List<Claim> claims = [new Claim(ClaimTypes.Role, role)];
        if (userId.HasValue)
        {
            claims.Add(new Claim("user_id", userId.Value.ToString("D")));
        }

        ClaimsPrincipal principal = new(new ClaimsIdentity(claims, "TestAuth"));
        DefaultHttpContext httpContext = new() { RequestServices = sp };
        httpContext.Request.RouteValues["storeId"] = storeId.ToString("D");

        return new AuthorizationHandlerContext([requirement], principal, httpContext);
    }

    private sealed class FakeDailyVendorSalesReader(IReadOnlyList<DailyVendorSalesRow> rows, DateTimeOffset nowUtc)
        : IDailyVendorSalesReader
    {
        public Task<ProjectionSnapshot<DailyVendorSalesRow>> GetByVendorAsync(
            Guid vendorId,
            DateOnly fromDate,
            DateOnly toDate,
            CancellationToken cancellationToken)
        {
            DailyVendorSalesRow[] filtered =
            [
                .. rows.Where(r => r.VendorId == vendorId && r.SaleDate >= fromDate && r.SaleDate <= toDate),
            ];
            return Task.FromResult(ProjectionSnapshot<DailyVendorSalesRow>.Create(filtered, r => r.LastProjectedAt, nowUtc));
        }
    }

    private sealed class FakeGmvReader(IReadOnlyList<GmvRow> rows, DateTimeOffset nowUtc) : IGmvReader
    {
        public Task<ProjectionSnapshot<GmvRow>> GetRangeAsync(
            DateOnly fromDate,
            DateOnly toDate,
            string? currencyCode,
            CancellationToken cancellationToken)
        {
            GmvRow[] filtered =
            [
                .. rows.Where(r =>
                    r.MetricDate >= fromDate &&
                    r.MetricDate <= toDate &&
                    (string.IsNullOrWhiteSpace(currencyCode) || string.Equals(r.CurrencyCode, currencyCode.Trim(), StringComparison.OrdinalIgnoreCase))),
            ];
            return Task.FromResult(ProjectionSnapshot<GmvRow>.Create(filtered, r => r.LastProjectedAt, nowUtc));
        }
    }

    private sealed class FakeFunnelReader(IReadOnlyList<FunnelRow> rows, DateTimeOffset nowUtc) : IFunnelReader
    {
        public Task<ProjectionSnapshot<FunnelRow>> GetRangeAsync(
            DateOnly fromDate,
            DateOnly toDate,
            CancellationToken cancellationToken)
        {
            FunnelRow[] filtered = [.. rows.Where(r => r.MetricDate >= fromDate && r.MetricDate <= toDate)];
            return Task.FromResult(ProjectionSnapshot<FunnelRow>.Create(filtered, r => r.LastProjectedAt, nowUtc));
        }
    }

    private sealed class FakeTakeRateReader(IReadOnlyList<TakeRateRow> rows, DateTimeOffset nowUtc) : ITakeRateReader
    {
        public Task<ProjectionSnapshot<TakeRateRow>> GetRangeAsync(
            DateOnly fromDate,
            DateOnly toDate,
            string? currencyCode,
            CancellationToken cancellationToken)
        {
            TakeRateRow[] filtered =
            [
                .. rows.Where(r =>
                    r.MetricDate >= fromDate &&
                    r.MetricDate <= toDate &&
                    (string.IsNullOrWhiteSpace(currencyCode) || string.Equals(r.CurrencyCode, currencyCode.Trim(), StringComparison.OrdinalIgnoreCase))),
            ];
            return Task.FromResult(ProjectionSnapshot<TakeRateRow>.Create(filtered, r => r.LastProjectedAt, nowUtc));
        }
    }

    private sealed class FakePaymentsApi : IPaymentsApi
    {
        public VendorBalanceDto? VendorBalance { get; set; }
        public TrialBalanceDto? TrialBalance { get; set; }
        public int VendorBalanceCallCount { get; private set; }
        public int TrialBalanceCallCount { get; private set; }
        public DateTimeOffset LastTrialBalanceAsOfUtc { get; private set; }
        public string? LastTrialBalanceCurrency { get; private set; }

        public Task<InitiatePaymentResultDto> InitiatePaymentAsync(InitiatePaymentRequestDto request, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<PaymentOperationResultDto> CapturePaymentAsync(CapturePaymentRequestDto request, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<PaymentOperationResultDto> VoidAuthorizationAsync(VoidAuthorizationRequestDto request, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<PaymentOperationResultDto> RefundPaymentAsync(RefundPaymentRequestDto request, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<PaymentIntentDto?> GetPaymentIntentAsync(Guid paymentIntentId, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<VendorBalanceDto?> GetVendorBalanceAsync(Guid vendorId, string currencyCode, CancellationToken cancellationToken)
        {
            VendorBalanceCallCount++;
            return Task.FromResult(VendorBalance);
        }

        public Task<TrialBalanceDto> GetTrialBalanceAsync(DateTimeOffset asOfUtc, string currencyCode, CancellationToken cancellationToken)
        {
            TrialBalanceCallCount++;
            LastTrialBalanceAsOfUtc = asOfUtc;
            LastTrialBalanceCurrency = currencyCode;
            return Task.FromResult(TrialBalance ?? new TrialBalanceDto(asOfUtc, currencyCode, 0, 0, []));
        }
    }

    private sealed class FakeVendorsApi(Guid allowedStoreId, Guid allowedUserId) : IVendorsApi
    {
        public Task<StoreDto?> GetStoreAsync(Guid storeId, CancellationToken cancellationToken)
            => Task.FromResult<StoreDto?>(null);

        public Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken cancellationToken)
            => Task.FromResult(storeId == allowedStoreId);

        public Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken)
            => Task.FromResult(storeId == allowedStoreId && userId == allowedUserId);
    }

    private sealed class FakeProjectionRebuilder(DateTimeOffset nowUtc) : IReportingProjectionRebuilder
    {
        public string? LastProjectionName { get; private set; }

        public Task<RebuildProjectionResponse> RebuildAsync(string normalizedProjectionName, CancellationToken cancellationToken)
        {
            LastProjectionName = normalizedProjectionName;
            string[] rebuilt = normalizedProjectionName == "all"
                ? ["daily_vendor_sales", "daily_funnel", "daily_gmv", "daily_take_rate"]
                : [normalizedProjectionName];
            return Task.FromResult(new RebuildProjectionResponse(normalizedProjectionName, rebuilt, 12, nowUtc));
        }
    }
}
