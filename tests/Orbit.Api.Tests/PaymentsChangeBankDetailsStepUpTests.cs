using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.Api.Security;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Security;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Presentation.Security;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.Payouts;
using Orbit.Modules.Payments.Application.Payouts.ChangeBankDetails;
using Orbit.Modules.Payments.Domain.Payouts;
using Orbit.Modules.Payments.Presentation;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Api.Tests;

public sealed class PaymentsChangeBankDetailsStepUpTests
{
    private const string ValidEgyptIban = "EG380019000500000000263180002";

    [Fact]
    public async Task VendorSignedInWithPasswordOnly_Returns401StepUpHint_AndDoesNotSaveBankDetails()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        Guid storeId = Guid.CreateVersion7();
        Guid ownerId = Guid.CreateVersion7();

        await using PayoutStepUpTestHost host = await PayoutStepUpTestHost.CreateAsync(now, ct);
        host.VendorsApi.AddMembership(storeId, ownerId);

        using HttpResponseMessage response = await host.PutBankDetailsAsync(
            storeId,
            ownerId,
            acr: "1",
            authTime: now.AddSeconds(-20),
            roles: ["VendorOwner"],
            ct: ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        AssertStepUpChallenge(response, expectedAcr: 2, expectedMaxAge: 300);

        ProblemDetails? problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(ct);
        Assert.NotNull(problem);
        Assert.Equal(401, problem.Status);
        Assert.Equal("insufficient_user_authentication", problem.Extensions["error"]?.ToString());
        Assert.Equal("2", problem.Extensions["acr_values"]?.ToString());
        Assert.Equal("300", problem.Extensions["max_age"]?.ToString());

        Assert.Null(await host.BankAccounts.GetByVendorIdAsync(storeId, ct));
    }

    [Fact]
    public async Task VendorWithStaleMfaAuthTime_Returns401StepUpHint()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 6, 12, 10, 0, TimeSpan.Zero);
        Guid storeId = Guid.CreateVersion7();
        Guid ownerId = Guid.CreateVersion7();

        await using PayoutStepUpTestHost host = await PayoutStepUpTestHost.CreateAsync(now, ct);
        host.VendorsApi.AddMembership(storeId, ownerId);

        using HttpResponseMessage response = await host.PutBankDetailsAsync(
            storeId,
            ownerId,
            acr: "2",
            authTime: now.AddSeconds(-301),
            roles: ["VendorOwner"],
            ct: ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        AssertStepUpChallenge(response, expectedAcr: 2, expectedMaxAge: 300);
        Assert.Null(await host.BankAccounts.GetByVendorIdAsync(storeId, ct));
    }

    [Fact]
    public async Task NonOwnerOrOtherStoreOwner_Returns403Forbidden_EvenWithPasswordOnly()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        Guid storeId = Guid.CreateVersion7();
        Guid otherOwnerId = Guid.CreateVersion7();

        await using PayoutStepUpTestHost host = await PayoutStepUpTestHost.CreateAsync(now, ct);

        // VendorOwner of a different store (not a member of storeId) -> 403 Forbidden (IDOR blocked).
        using HttpResponseMessage idorResponse = await host.PutBankDetailsAsync(
            storeId,
            otherOwnerId,
            acr: "1",
            authTime: now.AddSeconds(-10),
            roles: ["VendorOwner"],
            ct: ct);

        Assert.Equal(HttpStatusCode.Forbidden, idorResponse.StatusCode);
        Assert.Empty(idorResponse.Headers.WwwAuthenticate);

        // Buyer role -> 403 Forbidden.
        using HttpResponseMessage buyerResponse = await host.PutBankDetailsAsync(
            storeId,
            otherOwnerId,
            acr: "2",
            authTime: now.AddSeconds(-10),
            roles: ["Buyer"],
            ct: ct);

        Assert.Equal(HttpStatusCode.Forbidden, buyerResponse.StatusCode);
    }

    [Fact]
    public async Task AfterMfaStepUp_BankDetailsSaveWith72hCoolingOff_BlockingExportUntilElapsed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        Guid storeId = Guid.CreateVersion7();
        Guid ownerId = Guid.CreateVersion7();
        Guid financeUserId = Guid.CreateVersion7();

        await using PayoutStepUpTestHost host = await PayoutStepUpTestHost.CreateAsync(now, ct);
        host.VendorsApi.AddMembership(storeId, ownerId);
        host.PayoutReadRepo.SetBalance(storeId, 250_000, "EGP");

        using HttpResponseMessage saveResponse = await host.PutBankDetailsAsync(
            storeId,
            ownerId,
            acr: "2",
            authTime: now.AddSeconds(-30),
            roles: ["VendorOwner"],
            ct: ct);

        Assert.Equal(HttpStatusCode.OK, saveResponse.StatusCode);
        ChangeBankDetailsResponse? saved = await saveResponse.Content.ReadFromJsonAsync<ChangeBankDetailsResponse>(ct);
        Assert.NotNull(saved);
        Assert.Equal(storeId, saved.VendorId);
        Assert.Equal("EG38****0002", saved.MaskedIban);
        Assert.True(saved.IsInCoolingOff);
        Assert.Equal(now.AddHours(72), saved.CoolingOffUntil);

        // Immediately after saving (inside 72h cooling-off): payout export blocks the vendor.
        using HttpResponseMessage blockedExport = await host.GetPayoutExportAsync(financeUserId, ["Finance"], ct);
        Assert.Equal(HttpStatusCode.OK, blockedExport.StatusCode);
        Assert.Equal("0", blockedExport.Headers.GetValues("X-Payout-Eligible-Count").Single());
        Assert.Equal("1", blockedExport.Headers.GetValues("X-Payout-Blocked-CoolingOff-Count").Single());
        Assert.Equal("no-store", blockedExport.Headers.CacheControl?.ToString());
        string blockedCsv = await blockedExport.Content.ReadAsStringAsync(ct);
        Assert.DoesNotContain(storeId.ToString("D"), blockedCsv, StringComparison.Ordinal);

        // Advance clock by 72 hours -> vendor is now eligible in CSV export.
        host.Clock.Advance(TimeSpan.FromHours(72));
        using HttpResponseMessage eligibleExport = await host.GetPayoutExportAsync(financeUserId, ["Finance"], ct);
        Assert.Equal(HttpStatusCode.OK, eligibleExport.StatusCode);
        Assert.Equal("1", eligibleExport.Headers.GetValues("X-Payout-Eligible-Count").Single());
        Assert.Equal("0", eligibleExport.Headers.GetValues("X-Payout-Blocked-CoolingOff-Count").Single());
        string eligibleCsv = await eligibleExport.Content.ReadAsStringAsync(ct);
        Assert.Contains(storeId.ToString("D"), eligibleCsv, StringComparison.Ordinal);
        Assert.Contains(",EGP,250000,2500.00,", eligibleCsv, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PayoutEndpoints_RequireFinanceRoleForExport_AndCarryFailClosedRevocationMetadata()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        await using PayoutStepUpTestHost host = await PayoutStepUpTestHost.CreateAsync(now, ct);

        using HttpResponseMessage forbiddenExport = await host.GetPayoutExportAsync(
            Guid.CreateVersion7(),
            ["VendorOwner"],
            ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenExport.StatusCode);

        EndpointDataSource endpointDataSource = host.Services.GetRequiredService<EndpointDataSource>();
        RouteEndpoint bankEndpoint = Assert.Single(
            endpointDataSource.Endpoints.OfType<RouteEndpoint>(),
            e => string.Equals(e.DisplayName, "HTTP: PUT /api/v1/payments/vendors/{storeId:guid}/bank-details", StringComparison.Ordinal)
                 || e.RoutePattern.RawText == "/api/v1/payments/vendors/{storeId:guid}/bank-details");
        RouteEndpoint exportEndpoint = Assert.Single(
            endpointDataSource.Endpoints.OfType<RouteEndpoint>(),
            e => e.RoutePattern.RawText == "/api/v1/payments/payouts/export");

        Assert.NotNull(bankEndpoint.Metadata.GetMetadata<FailClosedOnRevocationStoreFailureAttribute>());
        Assert.NotNull(exportEndpoint.Metadata.GetMetadata<FailClosedOnRevocationStoreFailureAttribute>());
    }

    private static void AssertStepUpChallenge(HttpResponseMessage response, int expectedAcr, int expectedMaxAge)
    {
        string? header = response.Headers.WwwAuthenticate.FirstOrDefault()?.ToString();
        Assert.NotNull(header);
        Assert.Contains("Bearer", header, StringComparison.Ordinal);
        Assert.Contains("error=\"insufficient_user_authentication\"", header, StringComparison.Ordinal);
        Assert.Contains($"acr_values=\"{expectedAcr}\"", header, StringComparison.Ordinal);
        Assert.Contains($"max_age=\"{expectedMaxAge}\"", header, StringComparison.Ordinal);
    }

    private sealed class PayoutStepUpTestHost : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private PayoutStepUpTestHost(
            WebApplication app,
            HttpClient client,
            ManualClock clock,
            StubVendorsApi vendorsApi,
            InMemoryBankAccountRepository bankAccounts,
            InMemoryPayoutReadRepository payoutReadRepo)
        {
            _app = app;
            Client = client;
            Clock = clock;
            VendorsApi = vendorsApi;
            BankAccounts = bankAccounts;
            PayoutReadRepo = payoutReadRepo;
        }

        public HttpClient Client { get; }

        public ManualClock Clock { get; }

        public StubVendorsApi VendorsApi { get; }

        public InMemoryBankAccountRepository BankAccounts { get; }

        public InMemoryPayoutReadRepository PayoutReadRepo { get; }

        public IServiceProvider Services => _app.Services;

        public static async Task<PayoutStepUpTestHost> CreateAsync(DateTimeOffset initialUtc, CancellationToken ct)
        {
            ManualClock clock = new(initialUtc);
            StubVendorsApi vendorsApi = new();
            InMemoryBankAccountRepository bankAccounts = new();
            InMemoryPayoutReadRepository payoutReadRepo = new(bankAccounts);

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Logging.ClearProviders();

            builder.Services.AddSingleton<TimeProvider>(clock);
            builder.Services.AddSingleton<IVendorsApi>(vendorsApi);
            builder.Services.AddSingleton<IBankAccountRepository>(bankAccounts);
            builder.Services.AddSingleton<IPayoutReadRepository>(payoutReadRepo);
            builder.Services.AddScoped<IPaymentsUnitOfWork, NoOpPaymentsUnitOfWork>();
            builder.Services.AddModuleUnitOfWork<IPaymentsUnitOfWork, IPaymentsUnitOfWork>();
            builder.Services.AddOptions<PayoutOptions>();
            builder.Services.AddOrbitDispatcher(options =>
                options.RegisterServicesFromAssemblyContaining<IPaymentsUnitOfWork>());

            builder.Services
                .AddAuthentication(StubAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, StubAuthHandler>(StubAuthHandler.SchemeName, _ => { });
            builder.Services.AddPaymentsAuthorization();
            builder.Services.AddSingleton<IAuthorizationHandler, StepUpAuthorizationHandler>();
            builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, StepUpAuthorizationMiddlewareResultHandler>();

            WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapPaymentsEndpoints();

            await app.StartAsync(ct);
            return new PayoutStepUpTestHost(app, app.GetTestClient(), clock, vendorsApi, bankAccounts, payoutReadRepo);
        }

        public Task<HttpResponseMessage> PutBankDetailsAsync(
            Guid storeId,
            Guid userId,
            string? acr,
            DateTimeOffset? authTime,
            string[] roles,
            CancellationToken ct)
        {
            HttpRequestMessage request = new(HttpMethod.Put, $"/api/v1/payments/vendors/{storeId:D}/bank-details")
            {
                Content = JsonContent.Create(new
                {
                    AccountHolderName = "Cairo Crafts LLC",
                    BankName = "Commercial International Bank",
                    Iban = ValidEgyptIban,
                    SwiftBic = "CIBEEGCX",
                    CurrencyCode = "EGP",
                }),
            };

            AttachAuthHeaders(request, userId, acr, authTime, roles);
            return Client.SendAsync(request, ct);
        }

        public Task<HttpResponseMessage> GetPayoutExportAsync(
            Guid userId,
            string[] roles,
            CancellationToken ct)
        {
            HttpRequestMessage request = new(HttpMethod.Get, "/api/v1/payments/payouts/export?currency=EGP");
            AttachAuthHeaders(request, userId, acr: "1", authTime: Clock.GetUtcNow(), roles);
            return Client.SendAsync(request, ct);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        private static void AttachAuthHeaders(
            HttpRequestMessage request,
            Guid userId,
            string? acr,
            DateTimeOffset? authTime,
            string[] roles)
        {
            request.Headers.Add(StubAuthHandler.SubjectHeader, userId.ToString("D", CultureInfo.InvariantCulture));
            if (acr is not null)
            {
                request.Headers.Add(StubAuthHandler.AcrHeader, acr);
            }

            if (authTime.HasValue)
            {
                request.Headers.Add(
                    StubAuthHandler.AuthTimeHeader,
                    authTime.Value.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
            }

            if (roles.Length > 0)
            {
                request.Headers.Add(StubAuthHandler.RolesHeader, string.Join(',', roles));
            }
        }
    }

    private sealed class StubAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "PaymentsStepUpTestAuth";
        public const string SubjectHeader = "X-Test-Sub";
        public const string AcrHeader = "X-Test-Acr";
        public const string AuthTimeHeader = "X-Test-AuthTime";
        public const string RolesHeader = "X-Test-Roles";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(SubjectHeader, out var sub) || string.IsNullOrWhiteSpace(sub.ToString()))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            List<Claim> claims = [new Claim("user_id", sub.ToString()), new Claim("sub", sub.ToString())];
            if (Request.Headers.TryGetValue(AcrHeader, out var acr) && !string.IsNullOrWhiteSpace(acr.ToString()))
            {
                claims.Add(new Claim("acr", acr.ToString()));
            }

            if (Request.Headers.TryGetValue(AuthTimeHeader, out var authTime) && !string.IsNullOrWhiteSpace(authTime.ToString()))
            {
                claims.Add(new Claim("auth_time", authTime.ToString()));
            }

            if (Request.Headers.TryGetValue(RolesHeader, out var roles) && !string.IsNullOrWhiteSpace(roles.ToString()))
            {
                foreach (string role in roles.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    claims.Add(new Claim(ClaimTypes.Role, role));
                }
            }

            ClaimsIdentity identity = new(claims, SchemeName);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
        }
    }

    private sealed class ManualClock(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private sealed class StubVendorsApi : IVendorsApi
    {
        private readonly ConcurrentDictionary<(Guid StoreId, Guid UserId), bool> _members = new();

        public void AddMembership(Guid storeId, Guid userId) => _members[(storeId, userId)] = true;

        public Task<StoreDto?> GetStoreAsync(Guid storeId, CancellationToken cancellationToken) =>
            Task.FromResult<StoreDto?>(null);

        public Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(_members.ContainsKey((storeId, userId)));
    }

    private sealed class InMemoryBankAccountRepository : IBankAccountRepository
    {
        private readonly ConcurrentDictionary<Guid, BankAccount> _accounts = new();

        public Task<BankAccount?> GetByVendorIdAsync(Guid vendorId, CancellationToken cancellationToken) =>
            Task.FromResult(_accounts.GetValueOrDefault(vendorId));

        public Task<IReadOnlyDictionary<Guid, BankAccount>> GetByVendorIdsAsync(
            IReadOnlyCollection<Guid> vendorIds,
            CancellationToken cancellationToken)
        {
            Dictionary<Guid, BankAccount> result = [];
            foreach (Guid vendorId in vendorIds)
            {
                if (_accounts.TryGetValue(vendorId, out BankAccount? account))
                {
                    result[vendorId] = account;
                }
            }

            return Task.FromResult<IReadOnlyDictionary<Guid, BankAccount>>(result);
        }

        public Task AddAsync(BankAccount bankAccount, CancellationToken cancellationToken)
        {
            _accounts[bankAccount.VendorId] = bankAccount;
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryPayoutReadRepository(InMemoryBankAccountRepository bankAccounts) : IPayoutReadRepository
    {
        private readonly ConcurrentDictionary<Guid, (long Balance, string Currency)> _balances = new();

        public void SetBalance(Guid vendorId, long minorUnits, string currencyCode) =>
            _balances[vendorId] = (minorUnits, currencyCode);

        public async Task<IReadOnlyList<VendorPayoutExportCandidate>> GetManualPayoutExportCandidatesAsync(
            string currencyCode,
            DateTimeOffset asOfUtc,
            CancellationToken cancellationToken)
        {
            List<VendorPayoutExportCandidate> result = [];
            foreach (KeyValuePair<Guid, (long Balance, string Currency)> pair in _balances)
            {
                if (!string.Equals(pair.Value.Currency, currencyCode, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                BankAccount? account = await bankAccounts.GetByVendorIdAsync(pair.Key, cancellationToken).ConfigureAwait(false);
                result.Add(new VendorPayoutExportCandidate(
                    pair.Key,
                    pair.Value.Balance,
                    pair.Value.Currency,
                    account?.Currency.Code,
                    account?.AccountHolderName,
                    account?.BankName,
                    account?.Iban,
                    account?.SwiftBic,
                    account?.CoolingOffUntil));
            }

            return result;
        }
    }

    private sealed class NoOpPaymentsUnitOfWork : IPaymentsUnitOfWork
    {
        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IUnitOfWorkTransaction>(new NoOpTx());

        private sealed class NoOpTx : IUnitOfWorkTransaction
        {
            public Task CommitAsync(CancellationToken cancellationToken) => Task.CompletedTask;

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
