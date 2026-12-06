using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;

using Dapper;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Security;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.Ledger;
using Orbit.Modules.Payments.Application.Ledger.ReleaseEscrow;
using Orbit.Modules.Payments.Application.PaymentIntents;
using Orbit.Modules.Payments.Application.Payouts.ChangeBankDetails;
using Orbit.Modules.Payments.Application.Reconciliation;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.Infrastructure;
using Orbit.Modules.Payments.Infrastructure.Jobs;
using Orbit.Modules.Payments.IntegrationTests.Fixtures;
using Orbit.Modules.Payments.Presentation;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Payments.IntegrationTests;

[Collection(PaymentsIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class Sprint9FinanceIntegrationTests(PaymentsIntegrationFixture fixture)
{
    private const string ValidEgyptIban = "EG380019000500000000263180002";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = null,
    };

    [Fact]
    public async Task TrialBalance_And_ReconciliationEndpoints_VerifyBalancedLedgerAndDiscrepancyOutbox_AgainstPostgreSql()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        await using PaymentsHttpTestHost host = await PaymentsHttpTestHost.StartAsync(fixture, ct);

        DateTimeOffset day1 = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
        DateTimeOffset day2 = new(2026, 12, 5, 11, 0, 0, TimeSpan.Zero);
        DateOnly reconciliationDate = DateOnly.FromDateTime(day2.UtcDateTime);

        fixture.Clock.SetUtcNow(day1);
        await PostCaptureAsync(host, 20_000, Currency.Egp, "s9-tb-day1", ct);
        await PostCaptureAsync(host, 12_000, Currency.Sar, "s9-tb-day1-sar", ct);

        fixture.Clock.SetUtcNow(day2);
        PaymentIntent day2Intent = await PostCaptureAsync(host, 30_000, Currency.Egp, "s9-tb-day2", ct);
        await PostRefundAsync(host, day2Intent, 5_000, "s9-ref-day2", ct);

        Guid financeUserId = Guid.CreateVersion7();

        // As-of Day 1 EGP trial balance excludes Day 2 entries and SAR entries.
        using (HttpResponseMessage day1Response = await host.GetAsync(
            $"/api/v1/payments/ledger/trial-balance?asOf={Uri.EscapeDataString(day1.ToString("O"))}&currency=EGP",
            financeUserId,
            ["Finance"],
            ct))
        {
            Assert.Equal(HttpStatusCode.OK, day1Response.StatusCode);
            Assert.Equal("no-store", day1Response.Headers.CacheControl?.ToString());

            TrialBalanceDto? tbDay1 = await day1Response.Content.ReadFromJsonAsync<TrialBalanceDto>(ct);
            Assert.NotNull(tbDay1);
            Assert.Equal("EGP", tbDay1.CurrencyCode);
            Assert.Equal(20_000, tbDay1.TotalDebitsMinorUnits);
            Assert.Equal(tbDay1.TotalDebitsMinorUnits, tbDay1.TotalCreditsMinorUnits);
        }

        // As-of Day 2 EGP trial balance includes Day 1 (20k) + Day 2 capture (30k) + Day 2 refund (5k) = 55k.
        using (HttpResponseMessage day2Response = await host.GetAsync(
            $"/api/v1/payments/ledger/trial-balance?asOf={Uri.EscapeDataString(day2.ToString("O"))}&currency=EGP",
            financeUserId,
            ["Finance"],
            ct))
        {
            Assert.Equal(HttpStatusCode.OK, day2Response.StatusCode);
            TrialBalanceDto? tbDay2 = await day2Response.Content.ReadFromJsonAsync<TrialBalanceDto>(ct);
            Assert.NotNull(tbDay2);
            Assert.Equal(55_000, tbDay2.TotalDebitsMinorUnits);
            Assert.Equal(tbDay2.TotalDebitsMinorUnits, tbDay2.TotalCreditsMinorUnits);
        }

        // Inject provider amount mismatch (-1_000) + missing refund (-5_000) + missing ledger item (+4_000) for Day 2.
        fixture.SettlementReports.SetReport(
            reconciliationDate,
            "EGP",
            [
                new ProviderSettlementLine("s9-tb-day2", "Capture", 29_000, "EGP", day2.AddMinutes(1)),
                new ProviderSettlementLine("s9-ghost-tx", "Capture", 4_000, "EGP", day2.AddMinutes(2)),
            ]);

        fixture.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 6, 2, 0, 0, TimeSpan.Zero));
        await using (AsyncServiceScope jobScope = host.CreateScope())
        {
            ReconciliationJob job = jobScope.ServiceProvider.GetRequiredService<ReconciliationJob>();
            ReconciliationJobResult jobResult = await job.ExecuteAsync(ct);
            Assert.Equal(reconciliationDate, jobResult.ReportDate);
            Assert.Equal(3, jobResult.TotalDiscrepanciesFound);
        }

        using (HttpResponseMessage recResponse = await host.GetAsync(
            $"/api/v1/payments/reconciliation?reportDate={reconciliationDate:yyyy-MM-dd}&currency=EGP",
            financeUserId,
            ["Finance"],
            ct))
        {
            Assert.Equal(HttpStatusCode.OK, recResponse.StatusCode);
            Assert.Equal("no-store", recResponse.Headers.CacheControl?.ToString());

            ReconciliationRunDto? report = await recResponse.Content.ReadFromJsonAsync<ReconciliationRunDto>(ct);
            Assert.NotNull(report);
            Assert.Equal("DiscrepanciesFound", report.Status);
            Assert.Equal(25_000, report.LedgerNetMinorUnits);
            Assert.Equal(33_000, report.ProviderNetMinorUnits);
            Assert.Equal(3, report.Discrepancies.Count);
            Assert.Contains(report.Discrepancies, d => d.Type == "AmountMismatch" && d.ProviderTransactionId == "s9-tb-day2" && d.DifferenceMinorUnits == -1_000);
            Assert.Contains(report.Discrepancies, d => d.Type == "MissingInProvider" && d.ProviderTransactionId == "s9-tb-day2" && d.OperationType == "Refund");
            Assert.Contains(report.Discrepancies, d => d.Type == "MissingInLedger" && d.ProviderTransactionId == "s9-ghost-tx");
        }

        await using NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct);
        List<string> outboxPayloads = [.. await conn.QueryAsync<string>(new CommandDefinition(
            "SELECT payload FROM payments.outbox_messages WHERE type = @Type;",
            new { Type = PaymentsEventTypes.ReconciliationDiscrepancyFound },
            cancellationToken: ct))];
        string payload = Assert.Single(outboxPayloads);
        ReconciliationDiscrepancyFoundIntegrationEvent? ev =
            JsonSerializer.Deserialize<ReconciliationDiscrepancyFoundIntegrationEvent>(payload, JsonOptions);
        Assert.NotNull(ev);
        Assert.Equal(reconciliationDate, ev.ReportDate);
        Assert.Equal(3, ev.DiscrepancyCount);
    }

    [Fact]
    public async Task ChangeBankDetails_EnforcesStepUpMfa401_And72HourCoolingOffInPayoutExport()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        await using PaymentsHttpTestHost host = await PaymentsHttpTestHost.StartAsync(fixture, ct);

        DateTimeOffset t0 = PaymentsIntegrationFixture.BaseUtcNow;
        fixture.Clock.SetUtcNow(t0);

        Guid storeId = Guid.CreateVersion7();
        Guid ownerId = Guid.CreateVersion7();
        Guid otherOwnerId = Guid.CreateVersion7();
        Guid financeUserId = Guid.CreateVersion7();
        host.VendorsApi.AddMembership(storeId, ownerId);

        // 1. Password-only session (acr=1) must receive 401 RFC 9470 step-up challenge and not persist bank details.
        using (HttpResponseMessage pwdOnlyResponse = await host.PutBankDetailsAsync(
            storeId,
            ownerId,
            acr: "1",
            authTime: t0.AddSeconds(-15),
            roles: ["VendorOwner"],
            ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, pwdOnlyResponse.StatusCode);
            AssertStepUpChallenge(pwdOnlyResponse, expectedAcr: 2, expectedMaxAge: 300);

            ProblemDetails? problem = await pwdOnlyResponse.Content.ReadFromJsonAsync<ProblemDetails>(ct);
            Assert.NotNull(problem);
            Assert.Equal(401, problem.Status);
            Assert.Equal("insufficient_user_authentication", problem.Extensions["error"]?.ToString());
        }

        // 2. Stale MFA (auth_time > 300s ago) must also return 401 step-up challenge.
        using (HttpResponseMessage staleMfaResponse = await host.PutBankDetailsAsync(
            storeId,
            ownerId,
            acr: "2",
            authTime: t0.AddSeconds(-301),
            roles: ["VendorOwner"],
            ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, staleMfaResponse.StatusCode);
            AssertStepUpChallenge(staleMfaResponse, expectedAcr: 2, expectedMaxAge: 300);
        }

        // 3. Non-member owner is blocked with 403 Forbidden (IDOR check).
        using (HttpResponseMessage idorResponse = await host.PutBankDetailsAsync(
            storeId,
            otherOwnerId,
            acr: "2",
            authTime: t0.AddSeconds(-10),
            roles: ["VendorOwner"],
            ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, idorResponse.StatusCode);
        }

        await using (NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct))
        {
            int countBeforeStepUp = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT COUNT(*) FROM payments.vendor_bank_accounts;", cancellationToken: ct));
            Assert.Equal(0, countBeforeStepUp);
        }

        // 4. Fresh step-up MFA (acr=2, auth_time within 300s) succeeds and enters 72h cooling-off.
        using (HttpResponseMessage successResponse = await host.PutBankDetailsAsync(
            storeId,
            ownerId,
            acr: "2",
            authTime: t0.AddSeconds(-30),
            roles: ["VendorOwner"],
            ct))
        {
            Assert.Equal(HttpStatusCode.OK, successResponse.StatusCode);
            ChangeBankDetailsResponse? saved = await successResponse.Content.ReadFromJsonAsync<ChangeBankDetailsResponse>(ct);
            Assert.NotNull(saved);
            Assert.Equal(storeId, saved.VendorId);
            Assert.True(saved.IsInCoolingOff);
            Assert.Equal(t0.AddHours(72), saved.CoolingOffUntil);
        }

        // Credit vendor payable balance so payout export would include them once cooling-off expires.
        await using (AsyncServiceScope scope = host.CreateScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            Result releaseResult = await dispatcher.SendAsync(
                new ReleaseEscrowCommand(Guid.CreateVersion7(), storeId, 240_000, "EGP", "s9-rel-1", "Sprint 9 cooling-off test"),
                ct);
            Assert.True(releaseResult.IsSuccess);
        }

        // 5. At T0 + 71h 59m 59s, payout CSV export excludes the vendor due to cooling-off.
        fixture.Clock.SetUtcNow(t0.AddHours(72).AddSeconds(-1));
        using (HttpResponseMessage blockedExport = await host.GetAsync(
            "/api/v1/payments/payouts/export?currency=EGP",
            financeUserId,
            ["Finance"],
            ct))
        {
            Assert.Equal(HttpStatusCode.OK, blockedExport.StatusCode);
            Assert.Equal("0", blockedExport.Headers.GetValues("X-Payout-Eligible-Count").Single());
            Assert.Equal("1", blockedExport.Headers.GetValues("X-Payout-Blocked-CoolingOff-Count").Single());
            string blockedCsv = await blockedExport.Content.ReadAsStringAsync(ct);
            Assert.DoesNotContain(storeId.ToString("D"), blockedCsv, StringComparison.Ordinal);
        }

        // 6. At T0 + 72h, cooling-off window has elapsed and payout CSV export includes the vendor.
        fixture.Clock.SetUtcNow(t0.AddHours(72));
        using (HttpResponseMessage eligibleExport = await host.GetAsync(
            "/api/v1/payments/payouts/export?currency=EGP",
            financeUserId,
            ["Finance"],
            ct))
        {
            Assert.Equal(HttpStatusCode.OK, eligibleExport.StatusCode);
            Assert.Equal("1", eligibleExport.Headers.GetValues("X-Payout-Eligible-Count").Single());
            Assert.Equal("0", eligibleExport.Headers.GetValues("X-Payout-Blocked-CoolingOff-Count").Single());
            string eligibleCsv = await eligibleExport.Content.ReadAsStringAsync(ct);
            Assert.Contains(storeId.ToString("D"), eligibleCsv, StringComparison.Ordinal);
            Assert.Contains(",EGP,240000,2400.00,", eligibleCsv, StringComparison.Ordinal);
        }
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

    private static async Task<PaymentIntent> PostCaptureAsync(
        PaymentsHttpTestHost host,
        long amountMinorUnits,
        Currency currency,
        string txId,
        CancellationToken ct)
    {
        await using AsyncServiceScope scope = host.CreateScope();
        IPaymentIntentRepository intentRepo = scope.ServiceProvider.GetRequiredService<IPaymentIntentRepository>();
        PaymentLedgerPoster poster = scope.ServiceProvider.GetRequiredService<PaymentLedgerPoster>();
        IPaymentsUnitOfWork uow = scope.ServiceProvider.GetRequiredService<IPaymentsUnitOfWork>();
        TimeProvider clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        Money amount = Money.FromMinorUnits(amountMinorUnits, currency).Value;
        PaymentIntent intent = PaymentIntent.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            amount,
            PaymentMethod.Meeza,
            CaptureMode.CaptureAtCheckout,
            $"pi-{txId}",
            clock).Value;
        Assert.True(intent.Capture(amount, ProviderReference.Create("paymob", txId).Value, clock).IsSuccess);

        await using IUnitOfWorkTransaction tx = await uow.BeginTransactionAsync(ct);
        await intentRepo.AddAsync(intent, ct);
        Result posted = await poster.PostCaptureAsync(intent, amount, $"cap-{txId}", $"Capture {txId}", ct);
        Assert.True(posted.IsSuccess);
        await tx.CommitAsync(ct);

        return intent;
    }

    private static async Task PostRefundAsync(
        PaymentsHttpTestHost host,
        PaymentIntent intent,
        long amountMinorUnits,
        string refundKey,
        CancellationToken ct)
    {
        await using AsyncServiceScope scope = host.CreateScope();
        PaymentLedgerPoster poster = scope.ServiceProvider.GetRequiredService<PaymentLedgerPoster>();
        IPaymentsUnitOfWork uow = scope.ServiceProvider.GetRequiredService<IPaymentsUnitOfWork>();

        Money amount = Money.FromMinorUnits(amountMinorUnits, intent.Amount.Currency).Value;

        await using IUnitOfWorkTransaction tx = await uow.BeginTransactionAsync(ct);
        Result posted = await poster.PostRefundAsync(intent, amount, refundKey, $"Refund {refundKey}", ct);
        Assert.True(posted.IsSuccess);
        await tx.CommitAsync(ct);
    }

    private sealed class PaymentsHttpTestHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client;

        private PaymentsHttpTestHost(WebApplication app, HttpClient client, StubVendorsApi vendorsApi)
        {
            _app = app;
            _client = client;
            VendorsApi = vendorsApi;
        }

        public StubVendorsApi VendorsApi { get; }

        public static async Task<PaymentsHttpTestHost> StartAsync(PaymentsIntegrationFixture fixture, CancellationToken ct)
        {
            StubVendorsApi vendorsApi = new();

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();

            builder.Services.AddProblemDetails();
            builder.Services.AddSingleton<TimeProvider>(fixture.Clock);
            builder.Services.AddSingleton<IProviderSettlementReportClient>(fixture.SettlementReports);
            builder.Services.AddSingleton<IVendorsApi>(vendorsApi);
            builder.Services.AddOrbitPersistence();
            builder.Services.AddPaymentsModule(fixture.ConnectionString);

            builder.Services
                .AddAuthentication(TestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            builder.Services.AddPaymentsAuthorization();
            builder.Services.AddSingleton<IAuthorizationHandler, TestStepUpAuthorizationHandler>();
            builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, TestStepUpMiddlewareResultHandler>();

            WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapPaymentsEndpoints();

            await app.StartAsync(ct).ConfigureAwait(false);
            HttpClient client = new() { BaseAddress = new Uri(app.Urls.First()) };
            return new PaymentsHttpTestHost(app, client, vendorsApi);
        }

        public AsyncServiceScope CreateScope() => _app.Services.CreateAsyncScope();

        public Task<HttpResponseMessage> GetAsync(
            string pathAndQuery,
            Guid userId,
            string[] roles,
            CancellationToken ct)
        {
            HttpRequestMessage request = new(HttpMethod.Get, pathAndQuery);
            AttachAuthHeaders(request, userId, acr: "1", authTime: null, roles);
            return _client.SendAsync(request, ct);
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
            return _client.SendAsync(request, ct);
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.StopAsync(CancellationToken.None).ConfigureAwait(false);
            await _app.DisposeAsync().ConfigureAwait(false);
        }

        private static void AttachAuthHeaders(
            HttpRequestMessage request,
            Guid userId,
            string? acr,
            DateTimeOffset? authTime,
            string[] roles)
        {
            request.Headers.Add(TestAuthHandler.SubjectHeader, userId.ToString("D", CultureInfo.InvariantCulture));
            if (acr is not null)
            {
                request.Headers.Add(TestAuthHandler.AcrHeader, acr);
            }

            if (authTime.HasValue)
            {
                request.Headers.Add(
                    TestAuthHandler.AuthTimeHeader,
                    authTime.Value.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
            }

            if (roles.Length > 0)
            {
                request.Headers.Add(TestAuthHandler.RolesHeader, string.Join(',', roles));
            }
        }
    }

    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "PaymentsIntegrationTestAuth";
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

            List<Claim> claims = [new("user_id", sub.ToString()), new("sub", sub.ToString())];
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

    private sealed class TestStepUpAuthorizationHandler(TimeProvider timeProvider)
        : AuthorizationHandler<StepUpMfaRequirement>
    {
        protected override Task HandleRequirementAsync(
            AuthorizationHandlerContext context,
            StepUpMfaRequirement requirement)
        {
            if (context.User.Identity?.IsAuthenticated != true)
            {
                return Task.CompletedTask;
            }

            string? rawAcr = context.User.FindFirst("acr")?.Value;
            if (!int.TryParse(rawAcr, NumberStyles.None, CultureInfo.InvariantCulture, out int acrLevel)
                || acrLevel < requirement.MinimumAcr)
            {
                RecordFailure(context, requirement, "Step-up MFA level is insufficient.");
                return Task.CompletedTask;
            }

            string? rawAuthTime = context.User.FindFirst("auth_time")?.Value;
            if (!long.TryParse(rawAuthTime, NumberStyles.Integer, CultureInfo.InvariantCulture, out long epochSeconds))
            {
                RecordFailure(context, requirement, "Recent MFA auth_time claim is missing.");
                return Task.CompletedTask;
            }

            DateTimeOffset authTime = DateTimeOffset.FromUnixTimeSeconds(epochSeconds);
            DateTimeOffset now = timeProvider.GetUtcNow();
            if ((now - authTime) > TimeSpan.FromSeconds(requirement.MaxAgeSeconds))
            {
                RecordFailure(context, requirement, "MFA authentication is older than max_age.");
                return Task.CompletedTask;
            }

            context.Succeed(requirement);
            return Task.CompletedTask;
        }

        private void RecordFailure(AuthorizationHandlerContext context, StepUpMfaRequirement requirement, string message)
        {
            if (context.Resource is HttpContext httpContext)
            {
                httpContext.Items[typeof(StepUpMfaFailureReason)] = new StepUpMfaFailureReason(
                    this,
                    requirement.MinimumAcr,
                    requirement.MaxAgeSeconds,
                    message);
            }
        }
    }

    private sealed class TestStepUpMiddlewareResultHandler : IAuthorizationMiddlewareResultHandler
    {
        private readonly AuthorizationMiddlewareResultHandler _defaultHandler = new();

        public async Task HandleAsync(
            RequestDelegate next,
            HttpContext context,
            AuthorizationPolicy policy,
            PolicyAuthorizationResult authorizeResult)
        {
            if (authorizeResult.Forbidden
                && authorizeResult.AuthorizationFailure is { } failure
                && failure.FailedRequirements.All(r => r is StepUpMfaRequirement)
                && failure.FailedRequirements.Any())
            {
                StepUpMfaRequirement[] failed = [.. failure.FailedRequirements.OfType<StepUpMfaRequirement>()];
                string acrValues = failed.Max(r => r.MinimumAcr).ToString(CultureInfo.InvariantCulture);
                string maxAge = failed.Min(r => r.MaxAgeSeconds).ToString(CultureInfo.InvariantCulture);
                string detail = context.Items.TryGetValue(typeof(StepUpMfaFailureReason), out object? raw)
                    && raw is StepUpMfaFailureReason reason
                    ? reason.Message
                    : "Step-up authentication required.";

                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.Headers.WWWAuthenticate =
                    $"Bearer error=\"insufficient_user_authentication\", acr_values=\"{acrValues}\", max_age=\"{maxAge}\"";

                ProblemDetails problem = new()
                {
                    Type = "https://orbit.market/problems/insufficient-user-authentication",
                    Title = "Step-up authentication required",
                    Status = StatusCodes.Status401Unauthorized,
                    Detail = detail,
                    Instance = context.Request.Path,
                };
                problem.Extensions["error"] = "insufficient_user_authentication";
                problem.Extensions["acr_values"] = acrValues;
                problem.Extensions["max_age"] = maxAge;

                context.Response.ContentType = "application/problem+json";
                await context.Response.WriteAsJsonAsync(problem, context.RequestAborted).ConfigureAwait(false);
                return;
            }

            await _defaultHandler.HandleAsync(next, context, policy, authorizeResult).ConfigureAwait(false);
        }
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
}
