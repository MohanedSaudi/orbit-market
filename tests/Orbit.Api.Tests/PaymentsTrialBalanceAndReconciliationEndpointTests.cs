using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Ledger;
using Orbit.Modules.Payments.Application.Ledger.GetTrialBalance;
using Orbit.Modules.Payments.Application.Reconciliation;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Presentation;

namespace Orbit.Api.Tests;

public sealed class PaymentsTrialBalanceAndReconciliationEndpointTests
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task FinanceOfficer_CanQueryTrialBalanceAsOfPastDate_WithDebitsEqualCredits()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset pastDate = new(2026, 12, 1, 23, 59, 59, TimeSpan.Zero);

        await using FinanceEndpointsTestHost host = await FinanceEndpointsTestHost.CreateAsync(FixedUtcNow, ct);
        host.LedgerRead.NextTrialBalance = new TrialBalanceDto(
            pastDate,
            "EGP",
            TotalDebitsMinorUnits: 50_000,
            TotalCreditsMinorUnits: 50_000,
            [
                new TrialBalanceLineDto(Guid.CreateVersion7(), "ASSET:PLATFORM_CASH:EGP", "Platform Cash (EGP)", "Asset", 50_000, 0),
                new TrialBalanceLineDto(Guid.CreateVersion7(), "LIABILITY:ESCROW:EGP", "Buyer Escrow Liability (EGP)", "Liability", 0, 50_000),
            ]);

        using HttpResponseMessage response = await host.GetAsync(
            $"/api/v1/payments/ledger/trial-balance?asOf={Uri.EscapeDataString(pastDate.ToString("O"))}&currency=EGP",
            role: "Finance",
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());

        TrialBalanceDto? dto = await response.Content.ReadFromJsonAsync<TrialBalanceDto>(ct);
        Assert.NotNull(dto);
        Assert.Equal("EGP", dto.CurrencyCode);
        Assert.Equal(pastDate, dto.AsOfUtc);
        Assert.Equal(50_000, dto.TotalDebitsMinorUnits);
        Assert.Equal(dto.TotalDebitsMinorUnits, dto.TotalCreditsMinorUnits);
        Assert.Equal(2, dto.Lines.Count);
    }

    [Fact]
    public async Task NonFinanceUser_AndUnauthenticatedCaller_AreRejectedFromTrialBalanceAndReconciliation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using FinanceEndpointsTestHost host = await FinanceEndpointsTestHost.CreateAsync(FixedUtcNow, ct);

        using HttpResponseMessage buyerTb = await host.GetAsync("/api/v1/payments/ledger/trial-balance", role: "Buyer", ct);
        Assert.Equal(HttpStatusCode.Forbidden, buyerTb.StatusCode);

        using HttpResponseMessage vendorRec = await host.GetAsync("/api/v1/payments/reconciliation", role: "VendorOwner", ct);
        Assert.Equal(HttpStatusCode.Forbidden, vendorRec.StatusCode);

        using HttpResponseMessage anonTb = await host.GetAsync("/api/v1/payments/ledger/trial-balance", role: null, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonTb.StatusCode);
    }

    [Fact]
    public async Task FinanceOfficer_GetsReconciliationReport_404WhenMissing_AndRunCommandIsNotExposedOverHttp()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateOnly reportDate = new(2026, 12, 5);
        await using FinanceEndpointsTestHost host = await FinanceEndpointsTestHost.CreateAsync(FixedUtcNow, ct);

        using HttpResponseMessage missing = await host.GetAsync(
            "/api/v1/payments/reconciliation?reportDate=2026-12-01&currency=EGP",
            role: "Admin",
            ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        host.ReconciliationRead.Seed(new ReconciliationRunDto(
            Guid.CreateVersion7(),
            reportDate,
            "paymob",
            "EGP",
            "DiscrepanciesFound",
            LedgerItemCount: 2,
            ProviderItemCount: 2,
            LedgerNetMinorUnits: 20_000,
            ProviderNetMinorUnits: 19_500,
            ExecutedAt: FixedUtcNow,
            [
                new ReconciliationDiscrepancyDto(
                    Guid.CreateVersion7(),
                    "AmountMismatch",
                    "tx-1",
                    Guid.CreateVersion7(),
                    "Capture",
                    20_000,
                    19_500,
                    -500,
                    "EGP",
                    "Amount differs"),
            ]));

        using HttpResponseMessage ok = await host.GetAsync(
            "/api/v1/payments/reconciliation?reportDate=2026-12-05&currency=EGP",
            role: "Finance",
            ct);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        ReconciliationRunDto? report = await ok.Content.ReadFromJsonAsync<ReconciliationRunDto>(ct);
        Assert.NotNull(report);
        Assert.Equal("DiscrepanciesFound", report.Status);
        Assert.Single(report.Discrepancies);

        // Invalid currency yields 400 ProblemDetails.
        using HttpResponseMessage badCurrency = await host.GetAsync(
            "/api/v1/payments/ledger/trial-balance?currency=ZZ",
            role: "Finance",
            ct);
        Assert.Equal(HttpStatusCode.BadRequest, badCurrency.StatusCode);
        ProblemDetails? problem = await badCurrency.Content.ReadFromJsonAsync<ProblemDetails>(ct);
        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);

        // Per AR-04, RunReconciliation is never exposed as a POST HTTP endpoint.
        using HttpRequestMessage postAttempt = new(HttpMethod.Post, "/api/v1/payments/reconciliation");
        postAttempt.Headers.Add("X-Test-Role", "Admin");
        using HttpResponseMessage postResp = await host.Client.SendAsync(postAttempt, ct);
        Assert.True(postResp.StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotFound);
    }

    private sealed class FinanceEndpointsTestHost : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private FinanceEndpointsTestHost(
            WebApplication app,
            HttpClient client,
            FakeLedgerReadRepository ledgerRead,
            FakeReconciliationReadRepository reconciliationRead)
        {
            _app = app;
            Client = client;
            LedgerRead = ledgerRead;
            ReconciliationRead = reconciliationRead;
        }

        public HttpClient Client { get; }

        public FakeLedgerReadRepository LedgerRead { get; }

        public FakeReconciliationReadRepository ReconciliationRead { get; }

        public static async Task<FinanceEndpointsTestHost> CreateAsync(DateTimeOffset utcNow, CancellationToken ct)
        {
            FakeLedgerReadRepository ledgerRead = new();
            FakeReconciliationReadRepository reconciliationRead = new();

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Services.AddSingleton<TimeProvider>(new FixedTimeProvider(utcNow));
            builder.Services.AddSingleton<ILedgerReadRepository>(ledgerRead);
            builder.Services.AddSingleton<IReconciliationReadRepository>(reconciliationRead);
            builder.Services.AddSingleton<IProviderSettlementReportClient, StubProviderClient>();
            builder.Services.AddOrbitDispatcher(o => o.RegisterServicesFromAssemblyContaining<GetTrialBalanceQuery>());

            builder.Services.AddAuthentication("Test")
                .AddScheme<AuthenticationSchemeOptions, HeaderAuthHandler>("Test", _ => { });
            builder.Services.AddPaymentsAuthorization();

            WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapPaymentsEndpoints();
            await app.StartAsync(ct).ConfigureAwait(false);

            return new FinanceEndpointsTestHost(app, app.GetTestClient(), ledgerRead, reconciliationRead);
        }

        public Task<HttpResponseMessage> GetAsync(string path, string? role, CancellationToken ct)
        {
            HttpRequestMessage request = new(HttpMethod.Get, path);
            if (!string.IsNullOrWhiteSpace(role))
            {
                request.Headers.Add("X-Test-Role", role);
            }

            return Client.SendAsync(request, ct);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class HeaderAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-Role", out Microsoft.Extensions.Primitives.StringValues roleValues))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            Claim[] claims =
            [
                new("sub", Guid.CreateVersion7().ToString("D")),
                new(ClaimTypes.Role, roleValues.ToString()),
            ];
            ClaimsIdentity identity = new(claims, "Test");
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), "Test")));
        }
    }

    private sealed class FakeLedgerReadRepository : ILedgerReadRepository
    {
        public TrialBalanceDto NextTrialBalance { get; set; } = new(FixedUtcNow, "EGP", 0, 0, []);

        public Task<VendorBalanceDto?> GetVendorBalanceAsync(Guid vendorId, string currencyCode, DateTimeOffset asOfUtc, CancellationToken cancellationToken) =>
            Task.FromResult<VendorBalanceDto?>(null);

        public Task<AccountStatementDto?> GetAccountStatementAsync(
            Guid ledgerAccountId,
            DateTimeOffset? fromUtc,
            DateTimeOffset? toUtc,
            int limit,
            DateTimeOffset? cursorPostedAt,
            Guid? cursorLineId,
            CancellationToken cancellationToken) =>
            Task.FromResult<AccountStatementDto?>(null);

        public Task<TrialBalanceDto> GetTrialBalanceAsync(DateTimeOffset asOfUtc, string currencyCode, CancellationToken cancellationToken) =>
            Task.FromResult(NextTrialBalance with { AsOfUtc = asOfUtc, CurrencyCode = currencyCode });
    }

    private sealed class FakeReconciliationReadRepository : IReconciliationReadRepository
    {
        private readonly Dictionary<(DateOnly, string, string), ReconciliationRunDto> _runs = [];

        public void Seed(ReconciliationRunDto run) =>
            _runs[(run.ReportDate, run.ProviderName, run.CurrencyCode)] = run;

        public Task<ReconciliationRunDto?> GetByDateAsync(
            DateOnly reportDate,
            string providerName,
            string currencyCode,
            CancellationToken cancellationToken)
        {
            _runs.TryGetValue((reportDate, providerName, currencyCode), out ReconciliationRunDto? found);
            return Task.FromResult(found);
        }
    }

    private sealed class StubProviderClient : IProviderSettlementReportClient
    {
        public string ProviderName => "paymob";

        public Task<Result<IReadOnlyList<ProviderSettlementLine>>> FetchDailySettlementReportAsync(
            DateOnly reportDate,
            string currencyCode,
            CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success<IReadOnlyList<ProviderSettlementLine>>([]));
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
