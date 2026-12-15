using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;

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
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Payments.Application.Ledger.GetTrialBalance;
using Orbit.Modules.Payments.Application.Ledger.GetVendorBalance;
using Orbit.Modules.Payments.Application.Ledger.ReleaseEscrow;
using Orbit.Modules.Payments.Application.Payouts;
using Orbit.Modules.Payments.Application.Payouts.ChangeBankDetails;
using Orbit.Modules.Payments.Application.Payouts.SendPayouts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Domain.Payouts;
using Orbit.Modules.Payments.Infrastructure;
using Orbit.Modules.Payments.Infrastructure.Jobs;
using Orbit.Modules.Payments.IntegrationTests.Fixtures;
using Orbit.Modules.Payments.Presentation;

namespace Orbit.Modules.Payments.IntegrationTests.Payouts;

[Collection(PaymentsIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class PayoutBatchFourEyesIntegrationTests(PaymentsIntegrationFixture fixture)
{
    private const string ValidEgyptIban1 = "EG380019000500000000263180002";
    private const string ValidEgyptIban2 = "EG110019000500000000263180003";
    private const string ValidEgyptIban3 = "EG810019000500000000263180004";

    [Fact]
    public async Task NightlyBuild_FourEyesStepUpApprove_BankIdempotentDispatch_AndPayoutFailedBalanceRestore_EndToEnd()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        await using PayoutHttpTestHost host = await PayoutHttpTestHost.StartAsync(fixture, ct);

        Guid vendorPaid = Guid.CreateVersion7();
        Guid vendorFailed = Guid.CreateVersion7();
        Guid vendorCoolingOff = Guid.CreateVersion7();
        Guid financeOfficerA = Guid.CreateVersion7();
        Guid financeOfficerB = Guid.CreateVersion7();

        // T0 - 80h: register bank accounts for vendorPaid and vendorFailed so their 72h cooling-off has elapsed.
        DateTimeOffset batchTime = new(2026, 12, 10, 1, 0, 0, TimeSpan.Zero);
        fixture.Clock.SetUtcNow(batchTime.AddHours(-80));

        await using (AsyncServiceScope scope = host.Services.CreateAsyncScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            Assert.True((await dispatcher.SendAsync(
                new ChangeBankDetailsCommand(vendorPaid, vendorPaid, "Nile Goods", "Banque Misr", ValidEgyptIban1, "BMISEGCX", "EGP"), ct)).IsSuccess);
            Assert.True((await dispatcher.SendAsync(
                new ChangeBankDetailsCommand(vendorFailed, vendorFailed, "Delta Crafts", "CIB", ValidEgyptIban2, "CIBEEGCX", "EGP"), ct)).IsSuccess);
        }

        // T0: credit vendor balances via ReleaseEscrow; register vendorCoolingOff inside 72h cooling-off window.
        fixture.Clock.SetUtcNow(batchTime);
        await using (AsyncServiceScope scope = host.Services.CreateAsyncScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            Assert.True((await dispatcher.SendAsync(
                new ReleaseEscrowCommand(Guid.CreateVersion7(), vendorPaid, 200_000, "EGP", "rel-paid-1", "Order settled"), ct)).IsSuccess);
            Assert.True((await dispatcher.SendAsync(
                new ReleaseEscrowCommand(Guid.CreateVersion7(), vendorFailed, 75_000, "EGP", "rel-fail-1", "Order settled"), ct)).IsSuccess);
            Assert.True((await dispatcher.SendAsync(
                new ReleaseEscrowCommand(Guid.CreateVersion7(), vendorCoolingOff, 120_000, "EGP", "rel-cool-1", "Order settled"), ct)).IsSuccess);
            Assert.True((await dispatcher.SendAsync(
                new ChangeBankDetailsCommand(vendorCoolingOff, vendorCoolingOff, "Fresh Bank", "QNB", ValidEgyptIban3, "QNBAEGCX", "EGP"), ct)).IsSuccess);
        }

        // 1. Nightly BuildPayoutBatchJob builds batch idempotently.
        BuildPayoutBatchJob nightlyJob = host.Services.GetRequiredService<BuildPayoutBatchJob>();
        BuildPayoutBatchJobResult firstJobRun = await nightlyJob.ExecuteAsync(ct);
        Assert.Equal(new DateOnly(2026, 12, 10), firstJobRun.BatchDate);
        Assert.Equal(1, firstJobRun.BatchesCreated);
        Assert.Equal(0, firstJobRun.BatchesReused);

        BuildPayoutBatchJobResult secondJobRun = await nightlyJob.ExecuteAsync(ct);
        Assert.Equal(0, secondJobRun.BatchesCreated);
        Assert.Equal(1, secondJobRun.BatchesReused);

        Guid batchId;
        string expectedBatchKey = "payout-batch:2026-12-10:EGP";
        await using (NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct))
        {
            batchId = await conn.QuerySingleAsync<Guid>(new CommandDefinition(
                "SELECT id FROM payments.payout_batches WHERE idempotency_key = @Key;",
                new { Key = expectedBatchKey },
                cancellationToken: ct));

            int lineCount = await conn.QuerySingleAsync<int>(new CommandDefinition(
                "SELECT COUNT(*) FROM payments.payout_lines WHERE payout_batch_id = @BatchId;",
                new { BatchId = batchId },
                cancellationToken: ct));
            Assert.Equal(2, lineCount);
        }

        // 2. Finance Officer A reviews batch.
        using (HttpResponseMessage reviewResponse = await host.PostAsync(
            $"/api/v1/payments/payout-batches/{batchId:D}/review",
            financeOfficerA,
            acr: "1",
            authTime: batchTime,
            roles: ["Finance"],
            ct))
        {
            Assert.Equal(HttpStatusCode.OK, reviewResponse.StatusCode);
            PayoutBatchDto? reviewed = await reviewResponse.Content.ReadFromJsonAsync<PayoutBatchDto>(ct);
            Assert.NotNull(reviewed);
            Assert.Equal(nameof(PayoutBatchStatus.Reviewed), reviewed.Status);
            Assert.Equal(financeOfficerA, reviewed.ReviewedBy);
        }

        // 3. Same Finance Officer A tries to approve even with step-up MFA -> 403 Forbidden (FourEyesViolation).
        using (HttpResponseMessage selfApprove = await host.PostAsync(
            $"/api/v1/payments/payout-batches/{batchId:D}/approve",
            financeOfficerA,
            acr: "2",
            authTime: batchTime,
            roles: ["Finance"],
            ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, selfApprove.StatusCode);
        }

        // 4. Different Finance Officer B tries to approve WITHOUT step-up MFA (acr=1) -> 401 RFC 9470 challenge.
        using (HttpResponseMessage weakMfaApprove = await host.PostAsync(
            $"/api/v1/payments/payout-batches/{batchId:D}/approve",
            financeOfficerB,
            acr: "1",
            authTime: batchTime,
            roles: ["Finance"],
            ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, weakMfaApprove.StatusCode);
            string wwwAuth = weakMfaApprove.Headers.WwwAuthenticate.ToString();
            Assert.Contains("insufficient_user_authentication", wwwAuth, StringComparison.Ordinal);
        }

        // 5. Configure bank rejection for vendorFailed; Finance Officer B approves WITH step-up MFA (acr=2, fresh auth_time).
        fixture.BankTransfers.FailVendor(vendorFailed, "Beneficiary IBAN closed");

        using (HttpResponseMessage approveResponse = await host.PostAsync(
            $"/api/v1/payments/payout-batches/{batchId:D}/approve",
            financeOfficerB,
            acr: "2",
            authTime: batchTime,
            roles: ["Finance"],
            ct))
        {
            Assert.Equal(HttpStatusCode.OK, approveResponse.StatusCode);
            SendPayoutsResponse? payload = await approveResponse.Content.ReadFromJsonAsync<SendPayoutsResponse>(ct);
            Assert.NotNull(payload);
            Assert.Equal(nameof(PayoutBatchStatus.PartiallyFailed), payload.Batch.Status);
            Assert.Equal(1, payload.SentCount);
            Assert.Equal(1, payload.FailedCount);
            Assert.False(payload.AlreadyProcessed);
        }

        // Verify BankTransferGateway received exactly 1 dispatch with the batch idempotency key.
        Assert.Single(fixture.BankTransfers.DispatchedBatches);
        Assert.Equal(expectedBatchKey, fixture.BankTransfers.DispatchedBatches[0].BatchIdempotencyKey);

        // 6. Verify ledger balances & strict trial balance:
        //    - vendorPaid balance is now 0 (paid out)
        //    - vendorFailed balance is RESTORED to 75,000 via mirror reversal
        //    - TrialBalance debits == credits
        await using (AsyncServiceScope scope = host.Services.CreateAsyncScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

            Result<VendorBalanceDto?> paidBalance = await dispatcher.SendAsync(
                new GetVendorBalanceQuery(vendorPaid, "EGP"), ct);
            Assert.True(paidBalance.IsSuccess);
            Assert.NotNull(paidBalance.Value);
            Assert.Equal(0, paidBalance.Value.AvailableMinorUnits);

            Result<VendorBalanceDto?> failedBalance = await dispatcher.SendAsync(
                new GetVendorBalanceQuery(vendorFailed, "EGP"), ct);
            Assert.True(failedBalance.IsSuccess);
            Assert.NotNull(failedBalance.Value);
            Assert.Equal(75_000, failedBalance.Value.AvailableMinorUnits);

            Result<TrialBalanceDto> trialBalance = await dispatcher.SendAsync(
                new GetTrialBalanceQuery(batchTime.AddMinutes(1), "EGP"), ct);
            Assert.True(trialBalance.IsSuccess);
            Assert.Equal(trialBalance.Value.TotalDebitsMinorUnits, trialBalance.Value.TotalCreditsMinorUnits);

            // 7. Retrying SendPayoutsCommand is idempotent: zero additional gateway calls.
            Result<SendPayoutsResponse> retry = await dispatcher.SendAsync(new SendPayoutsCommand(batchId), ct);
            Assert.True(retry.IsSuccess);
            Assert.True(retry.Value.AlreadyProcessed);
            Assert.Single(fixture.BankTransfers.DispatchedBatches);
        }

        // 8. Verify all 4 payout integration events + LedgerReversalPosted were persisted to payments.outbox_messages.
        await using (NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct))
        {
            List<string> outboxTypes = (await conn.QueryAsync<string>(new CommandDefinition(
                "SELECT type FROM payments.outbox_messages;",
                cancellationToken: ct))).ToList();

            Assert.Contains(PaymentsEventTypes.PayoutBatchBuilt, outboxTypes);
            Assert.Contains(PaymentsEventTypes.PayoutBatchApproved, outboxTypes);
            Assert.Contains(PaymentsEventTypes.PayoutSent, outboxTypes);
            Assert.Contains(PaymentsEventTypes.PayoutFailed, outboxTypes);
            Assert.Contains(PaymentsEventTypes.LedgerReversalPosted, outboxTypes);
        }
    }

    [Fact]
    public async Task FourEyesSecurity_BlocksNonFinance_UnreviewedApprove_StaleStepUp_AndDuplicateHttpApproval()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);
        await using PayoutHttpTestHost host = await PayoutHttpTestHost.StartAsync(fixture, ct);

        Guid vendorId = Guid.CreateVersion7(), officerA = Guid.CreateVersion7(), officerB = Guid.CreateVersion7(), officerC = Guid.CreateVersion7();
        DateTimeOffset batchTime = new(2026, 12, 11, 1, 0, 0, TimeSpan.Zero);

        fixture.Clock.SetUtcNow(batchTime.AddHours(-80));
        await using (AsyncServiceScope scope = host.Services.CreateAsyncScope())
        {
            Assert.True((await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(
                new ChangeBankDetailsCommand(vendorId, vendorId, "Cairo Goods", "CIB", ValidEgyptIban1, "CIBEEGCX", "EGP"), ct)).IsSuccess);
        }

        fixture.Clock.SetUtcNow(batchTime);
        await using (AsyncServiceScope scope = host.Services.CreateAsyncScope())
        {
            Assert.True((await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(
                new ReleaseEscrowCommand(Guid.CreateVersion7(), vendorId, 50_000, "EGP", "rel-sec-1", "Settled"), ct)).IsSuccess);
        }

        await host.Services.GetRequiredService<BuildPayoutBatchJob>().ExecuteAsync(ct);
        await using NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct);
        Guid batchId = await conn.QuerySingleAsync<Guid>(new CommandDefinition(
            "SELECT id FROM payments.payout_batches WHERE idempotency_key = @Key;", new { Key = "payout-batch:2026-12-11:EGP" }, cancellationToken: ct));

        using HttpResponseMessage nonFinanceReview = await host.PostAsync($"/api/v1/payments/payout-batches/{batchId:D}/review", vendorId, "2", batchTime, ["VendorOwner"], ct);
        using HttpResponseMessage nonFinanceApprove = await host.PostAsync($"/api/v1/payments/payout-batches/{batchId:D}/approve", vendorId, "2", batchTime, ["VendorOwner"], ct);
        Assert.Equal(HttpStatusCode.Forbidden, nonFinanceReview.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, nonFinanceApprove.StatusCode);

        using HttpResponseMessage unreviewed = await host.PostAsync($"/api/v1/payments/payout-batches/{batchId:D}/approve", officerB, "2", batchTime, ["Finance"], ct);
        Assert.Equal(HttpStatusCode.Conflict, unreviewed.StatusCode);
        Assert.Empty(fixture.BankTransfers.DispatchedBatches);

        using HttpResponseMessage reviewed = await host.PostAsync($"/api/v1/payments/payout-batches/{batchId:D}/review", officerA, "1", batchTime, ["Finance"], ct);
        Assert.Equal(HttpStatusCode.OK, reviewed.StatusCode);

        using HttpResponseMessage staleMfa = await host.PostAsync($"/api/v1/payments/payout-batches/{batchId:D}/approve", officerB, "2", batchTime.AddMinutes(-10), ["Finance"], ct);
        Assert.Equal(HttpStatusCode.Unauthorized, staleMfa.StatusCode);
        Assert.Contains("insufficient_user_authentication", staleMfa.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
        Assert.Contains("max_age=\"300\"", staleMfa.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
        Assert.Empty(fixture.BankTransfers.DispatchedBatches);

        using HttpResponseMessage approved = await host.PostAsync($"/api/v1/payments/payout-batches/{batchId:D}/approve", officerB, "2", batchTime, ["Finance"], ct);
        using HttpResponseMessage duplicate = await host.PostAsync($"/api/v1/payments/payout-batches/{batchId:D}/approve", officerC, "2", batchTime, ["Finance"], ct);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Single(fixture.BankTransfers.DispatchedBatches);
    }

    private sealed class PayoutHttpTestHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client;

        private PayoutHttpTestHost(WebApplication app, HttpClient client)
        {
            _app = app;
            _client = client;
        }

        public IServiceProvider Services => _app.Services;

        public static async Task<PayoutHttpTestHost> StartAsync(PaymentsIntegrationFixture fixture, CancellationToken ct)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();

            builder.Services.AddSingleton<TimeProvider>(fixture.Clock);
            builder.Services.AddSingleton<IBankTransferGateway>(fixture.BankTransfers);
            builder.Services.AddOrbitPersistence();
            builder.Services.AddPaymentsModule(fixture.ConnectionString);
            builder.Services.AddPaymentsAuthorization();

            builder.Services
                .AddAuthentication(TestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            builder.Services.AddSingleton<IAuthorizationHandler, TestStepUpAuthorizationHandler>();
            builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, TestStepUpMiddlewareResultHandler>();

            WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapPaymentsEndpoints();

            await app.StartAsync(ct).ConfigureAwait(false);
            string baseAddress = app.Urls.Single();
            HttpClient client = new() { BaseAddress = new Uri(baseAddress) };
            return new PayoutHttpTestHost(app, client);
        }

        public Task<HttpResponseMessage> PostAsync(
            string path,
            Guid userId,
            string? acr,
            DateTimeOffset? authTime,
            string[] roles,
            CancellationToken ct)
        {
            HttpRequestMessage request = new(HttpMethod.Post, path);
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

            return _client.SendAsync(request, ct);
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.StopAsync(CancellationToken.None).ConfigureAwait(false);
            await _app.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "PayoutFourEyesTestAuth";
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
            if ((timeProvider.GetUtcNow() - authTime) > TimeSpan.FromSeconds(requirement.MaxAgeSeconds))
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
                context.Response.ContentType = "application/problem+json";
                await context.Response.WriteAsJsonAsync(problem, context.RequestAborted).ConfigureAwait(false);
                return;
            }

            await _defaultHandler.HandleAsync(next, context, policy, authorizeResult).ConfigureAwait(false);
        }
    }
}
