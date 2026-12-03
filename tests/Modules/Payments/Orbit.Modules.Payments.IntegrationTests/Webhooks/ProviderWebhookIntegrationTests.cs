using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;

using Dapper;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Infrastructure;
using Orbit.Modules.Payments.IntegrationTests.Fixtures;
using Orbit.Modules.Payments.Presentation;

namespace Orbit.Modules.Payments.IntegrationTests.Webhooks;

[Collection(PaymentsIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class ProviderWebhookIntegrationTests(PaymentsIntegrationFixture fixture)
{
    private const string TestWebhookSecret = "orbit-integration-webhook-hmac-secret-2026";

    [Fact]
    public async Task DuplicateProviderWebhook_Returns200Twice_AndMutatesIntentLedgerAndOutboxOnce()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        await using WebhookTestHost host = await WebhookTestHost.StartAsync(fixture, TestWebhookSecret, enableCardAuthThenCapture: false, ct);

        Guid paymentIntentId;
        await using (AsyncServiceScope scope = host.CreateScope())
        {
            IPaymentsApi api = scope.ServiceProvider.GetRequiredService<IPaymentsApi>();
            InitiatePaymentResultDto initiated = await api.InitiatePaymentAsync(
                new InitiatePaymentRequestDto(Guid.CreateVersion7(), Guid.CreateVersion7(), 15_000, "EGP", "Meeza", "idem-dup-webhook-1"),
                ct);
            Assert.True(initiated.Succeeded);
            paymentIntentId = initiated.PaymentIntentId!.Value;
        }

        string body = BuildWebhookPayload("paymob-evt-dup-100", "captured", paymentIntentId, "pm-tx-100", 15_000, "EGP");

        using HttpResponseMessage first = await host.PostSignedWebhookAsync(body, ct);
        using HttpResponseMessage second = await host.PostSignedWebhookAsync(body, ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        string firstJson = await first.Content.ReadAsStringAsync(ct);
        string secondJson = await second.Content.ReadAsStringAsync(ct);
        Assert.Contains("processed", firstJson, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("duplicate", secondJson, StringComparison.OrdinalIgnoreCase);

        await using NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct);
        int inboxCount = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM payments.inbox_messages;", cancellationToken: ct));
        int journalEntryCount = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM payments.journal_entries;", cancellationToken: ct));
        int outboxCount = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM payments.outbox_messages WHERE type = @Type;",
            new { Type = PaymentsEventTypes.PaymentCaptured },
            cancellationToken: ct));

        Assert.Equal(1, inboxCount);
        Assert.Equal(1, journalEntryCount);
        Assert.Equal(1, outboxCount);

        await using AsyncServiceScope verifyScope = host.CreateScope();
        PaymentIntentDto? intent = await verifyScope.ServiceProvider
            .GetRequiredService<IPaymentsApi>()
            .GetPaymentIntentAsync(paymentIntentId, ct);
        Assert.NotNull(intent);
        Assert.Equal("Captured", intent.Status);
        Assert.Equal(15_000, intent.CapturedAmountMinorUnits);
    }

    [Fact]
    public async Task ConcurrentDuplicateProviderWebhooks_SerializeOnInboxConstraint_AndMutateOnce()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        await using WebhookTestHost host = await WebhookTestHost.StartAsync(fixture, TestWebhookSecret, enableCardAuthThenCapture: false, ct);

        Guid paymentIntentId;
        await using (AsyncServiceScope scope = host.CreateScope())
        {
            InitiatePaymentResultDto initiated = await scope.ServiceProvider
                .GetRequiredService<IPaymentsApi>()
                .InitiatePaymentAsync(
                    new InitiatePaymentRequestDto(Guid.CreateVersion7(), Guid.CreateVersion7(), 42_000, "EGP", "MobileWallet", "idem-race-1"),
                    ct);
            Assert.True(initiated.Succeeded);
            paymentIntentId = initiated.PaymentIntentId!.Value;
        }

        string body = BuildWebhookPayload("paymob-evt-race-500", "captured", paymentIntentId, "pm-tx-race", 42_000, "EGP");

        Task<HttpResponseMessage>[] tasks = [.. Enumerable.Range(0, 5).Select(_ => host.PostSignedWebhookAsync(body, ct))];
        HttpResponseMessage[] responses = await Task.WhenAll(tasks);

        try
        {
            foreach (HttpResponseMessage response in responses)
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }
        }
        finally
        {
            foreach (HttpResponseMessage response in responses)
            {
                response.Dispose();
            }
        }

        await using NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct);
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM payments.inbox_messages;", cancellationToken: ct)));
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM payments.journal_entries;", cancellationToken: ct)));
        Assert.Equal(2, await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM payments.journal_lines;", cancellationToken: ct)));
        (long debits, long credits) = await conn.QuerySingleAsync<(long, long)>(new CommandDefinition(
            "SELECT COALESCE(SUM(debit_minor_units), 0), COALESCE(SUM(credit_minor_units), 0) FROM payments.journal_lines;",
            cancellationToken: ct));
        Assert.Equal(42_000, debits);
        Assert.Equal(42_000, credits);
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM payments.outbox_messages WHERE type = @Type;",
            new { Type = PaymentsEventTypes.PaymentCaptured },
            cancellationToken: ct)));
    }

    [Fact]
    public async Task WebhookAndApiLifecycle_AuthCaptureRefund_BalancesLedger_AndRollsBackInboxOnNotFound()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        await using WebhookTestHost host = await WebhookTestHost.StartAsync(fixture, TestWebhookSecret, enableCardAuthThenCapture: true, ct);

        // Unknown PaymentIntent returns 404 and rolls back the inbox insert atomically.
        string unknownBody = BuildWebhookPayload("paymob-evt-missing", "authorized", Guid.CreateVersion7(), "pm-tx-missing", 5_000, "EGP");
        using (HttpResponseMessage missingResponse = await host.PostSignedWebhookAsync(unknownBody, ct))
        {
            Assert.Equal(HttpStatusCode.NotFound, missingResponse.StatusCode);
        }

        await using (NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct))
        {
            Assert.Equal(0, await conn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT COUNT(*) FROM payments.inbox_messages;", cancellationToken: ct)));
        }

        // Full lifecycle: InitiatePayment (AuthThenCapture) -> Authorized webhook -> CapturePayment -> RefundPayment.
        Guid paymentIntentId;
        await using (AsyncServiceScope scope = host.CreateScope())
        {
            InitiatePaymentResultDto initiated = await scope.ServiceProvider
                .GetRequiredService<IPaymentsApi>()
                .InitiatePaymentAsync(
                    new InitiatePaymentRequestDto(Guid.CreateVersion7(), Guid.CreateVersion7(), 50_000, "EGP", "Card", "idem-e2e-1"),
                    ct);
            Assert.True(initiated.Succeeded);
            Assert.Equal("AuthThenCapture", initiated.CaptureMode);
            paymentIntentId = initiated.PaymentIntentId!.Value;
        }

        string authBody = BuildWebhookPayload("paymob-evt-auth-1", "authorized", paymentIntentId, "pm-tx-auth-1", 50_000, "EGP");
        using (HttpResponseMessage authResponse = await host.PostSignedWebhookAsync(authBody, ct))
        {
            Assert.Equal(HttpStatusCode.OK, authResponse.StatusCode);
        }

        await using (AsyncServiceScope scope = host.CreateScope())
        {
            IPaymentsApi api = scope.ServiceProvider.GetRequiredService<IPaymentsApi>();
            PaymentOperationResultDto cap = await api.CapturePaymentAsync(
                new CapturePaymentRequestDto(paymentIntentId, 50_000, "EGP", "idem-e2e-cap"),
                ct);
            Assert.True(cap.Succeeded);
            Assert.Equal("Captured", cap.Status);
        }

        // Record hot-account xmin after first capture; subsequent refund must NOT touch ledger_accounts.xmin.
        uint cashXminBefore;
        uint escrowXminBefore;
        await using (NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct))
        {
            cashXminBefore = await conn.QuerySingleAsync<uint>(new CommandDefinition(
                "SELECT xmin::text::bigint FROM payments.ledger_accounts WHERE code = 'ASSET:PLATFORM_CASH:EGP';",
                cancellationToken: ct));
            escrowXminBefore = await conn.QuerySingleAsync<uint>(new CommandDefinition(
                "SELECT xmin::text::bigint FROM payments.ledger_accounts WHERE code = 'LIABILITY:ESCROW:EGP';",
                cancellationToken: ct));
        }

        await using (AsyncServiceScope scope = host.CreateScope())
        {
            IPaymentsApi api = scope.ServiceProvider.GetRequiredService<IPaymentsApi>();
            PaymentOperationResultDto refund = await api.RefundPaymentAsync(
                new RefundPaymentRequestDto(paymentIntentId, 15_000, "EGP", "Partial return", "idem-e2e-ref"),
                ct);
            Assert.True(refund.Succeeded);
            Assert.Equal("PartiallyRefunded", refund.Status);
            Assert.Equal(15_000, refund.RefundedAmountMinorUnits);
        }

        await using (NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct))
        {
            uint cashXminAfter = await conn.QuerySingleAsync<uint>(new CommandDefinition(
                "SELECT xmin::text::bigint FROM payments.ledger_accounts WHERE code = 'ASSET:PLATFORM_CASH:EGP';",
                cancellationToken: ct));
            uint escrowXminAfter = await conn.QuerySingleAsync<uint>(new CommandDefinition(
                "SELECT xmin::text::bigint FROM payments.ledger_accounts WHERE code = 'LIABILITY:ESCROW:EGP';",
                cancellationToken: ct));
            Assert.Equal(cashXminBefore, cashXminAfter);
            Assert.Equal(escrowXminBefore, escrowXminAfter);

            // Global trial balance: total debits == total credits == 65_000 (50_000 capture + 15_000 refund).
            (long TotalDebits, long TotalCredits) totals = await conn.QuerySingleAsync<(long, long)>(new CommandDefinition(
                "SELECT COALESCE(SUM(debit_minor_units), 0), COALESCE(SUM(credit_minor_units), 0) FROM payments.journal_lines;",
                cancellationToken: ct));
            Assert.Equal(65_000, totals.TotalDebits);
            Assert.Equal(65_000, totals.TotalCredits);

            int outboxCount = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT COUNT(*) FROM payments.outbox_messages WHERE type = ANY(@Types);",
                new
                {
                    Types = new[]
                    {
                        PaymentsEventTypes.PaymentAuthorized,
                        PaymentsEventTypes.PaymentCaptured,
                        PaymentsEventTypes.RefundIssued,
                    },
                },
                cancellationToken: ct));
            Assert.Equal(3, outboxCount);
        }
    }

    [Fact]
    public async Task SecondCaptureWebhookWithDistinctEventId_AfterFullCapture_RejectsAndLeavesLedgerUnchanged()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);
        await using WebhookTestHost host = await WebhookTestHost.StartAsync(fixture, TestWebhookSecret, enableCardAuthThenCapture: false, ct);
        Guid paymentIntentId = await InitiatePaymentAsync(host, 20_000, "Meeza", "idem-cap-distinct-1", ct);

        using HttpResponseMessage first = await host.PostSignedWebhookAsync(
            BuildWebhookPayload("paymob-evt-cap-1", "captured", paymentIntentId, "pm-tx-cap-1", 20_000, "EGP"), ct);
        using HttpResponseMessage second = await host.PostSignedWebhookAsync(
            BuildWebhookPayload("paymob-evt-cap-2", "captured", paymentIntentId, "pm-tx-cap-2", 20_000, "EGP"), ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);

        await using NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct);
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM payments.inbox_messages;", cancellationToken: ct)));
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM payments.journal_entries;", cancellationToken: ct)));
        (long debits, long credits) = await conn.QuerySingleAsync<(long, long)>(new CommandDefinition(
            "SELECT COALESCE(SUM(debit_minor_units), 0), COALESCE(SUM(credit_minor_units), 0) FROM payments.journal_lines;", cancellationToken: ct));
        Assert.Equal(20_000, debits);
        Assert.Equal(20_000, credits);
    }

    [Fact]
    public async Task AuthorizedWebhookFollowedByLateAuthVoid_VoidsIntentWithZeroLedgerEntries_AndDuplicateVoidIsSafe()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);
        await using WebhookTestHost host = await WebhookTestHost.StartAsync(fixture, TestWebhookSecret, enableCardAuthThenCapture: true, ct);
        Guid paymentIntentId = await InitiatePaymentAsync(host, 35_000, "Card", "idem-late-void-1", ct);

        using HttpResponseMessage authRes = await host.PostSignedWebhookAsync(
            BuildWebhookPayload("paymob-evt-late-auth-1", "authorized", paymentIntentId, "pm-tx-late-1", 35_000, "EGP"), ct);
        Assert.Equal(HttpStatusCode.OK, authRes.StatusCode);

        await using (AsyncServiceScope scope = host.CreateScope())
        {
            IPaymentsApi api = scope.ServiceProvider.GetRequiredService<IPaymentsApi>();
            PaymentOperationResultDto voided = await api.VoidAuthorizationAsync(
                new VoidAuthorizationRequestDto(paymentIntentId, "LatePaymentAuthorized", "late-void:test-1"), ct);
            Assert.True(voided.Succeeded);
            Assert.Equal("Voided", voided.Status);

            PaymentOperationResultDto retry = await api.VoidAuthorizationAsync(
                new VoidAuthorizationRequestDto(paymentIntentId, "LatePaymentAuthorized", "late-void:test-2"), ct);
            Assert.False(retry.Succeeded);
            Assert.Equal("Payments.InvalidStatusTransition", retry.ErrorCode);
        }

        await using NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct);
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM payments.journal_entries;", cancellationToken: ct)));
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM payments.outbox_messages WHERE type = @Type;", new { Type = PaymentsEventTypes.PaymentVoided }, cancellationToken: ct)));
    }

    [Fact]
    public async Task DeclinedProviderWebhook_TransitionsToFailedStagesOutboxOnce_AndIgnoresDuplicate()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);
        await using WebhookTestHost host = await WebhookTestHost.StartAsync(fixture, TestWebhookSecret, enableCardAuthThenCapture: true, ct);
        Guid paymentIntentId = await InitiatePaymentAsync(host, 18_000, "Card", "idem-declined-wh-1", ct);

        string body = BuildWebhookPayload("paymob-evt-declined-1", "declined", paymentIntentId, "pm-tx-dec-1", 18_000, "EGP", "Insufficient funds");
        using HttpResponseMessage first = await host.PostSignedWebhookAsync(body, ct);
        using HttpResponseMessage second = await host.PostSignedWebhookAsync(body, ct);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Contains("duplicate", await second.Content.ReadAsStringAsync(ct), StringComparison.OrdinalIgnoreCase);

        await using AsyncServiceScope verifyScope = host.CreateScope();
        PaymentIntentDto? intent = await verifyScope.ServiceProvider.GetRequiredService<IPaymentsApi>().GetPaymentIntentAsync(paymentIntentId, ct);
        Assert.Equal("Failed", intent?.Status);

        await using NpgsqlConnection conn = await fixture.OpenConnectionAsync(ct);
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM payments.inbox_messages;", cancellationToken: ct)));
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM payments.journal_entries;", cancellationToken: ct)));
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM payments.outbox_messages WHERE type = @Type;", new { Type = PaymentsEventTypes.PaymentFailed }, cancellationToken: ct)));
    }

    private static async Task<Guid> InitiatePaymentAsync(WebhookTestHost host, long amountMinorUnits, string method, string key, CancellationToken ct)
    {
        await using AsyncServiceScope scope = host.CreateScope();
        InitiatePaymentResultDto initiated = await scope.ServiceProvider.GetRequiredService<IPaymentsApi>().InitiatePaymentAsync(
            new InitiatePaymentRequestDto(Guid.CreateVersion7(), Guid.CreateVersion7(), amountMinorUnits, "EGP", method, key), ct);
        Assert.True(initiated.Succeeded);
        return initiated.PaymentIntentId!.Value;
    }

    private static string BuildWebhookPayload(
        string eventId,
        string type,
        Guid paymentIntentId,
        string providerTxId,
        long amountMinorUnits,
        string currencyCode,
        string? failureReason = null) =>
        failureReason is null
            ? $$$"""{"event_id":"{{{eventId}}}","type":"{{{type}}}","obj":{"id":"{{{providerTxId}}}","special_reference":"{{{paymentIntentId:D}}}","amount_cents":{{{amountMinorUnits}}},"currency":"{{{currencyCode}}}"}}"""
            : $$$"""{"event_id":"{{{eventId}}}","type":"{{{type}}}","obj":{"id":"{{{providerTxId}}}","special_reference":"{{{paymentIntentId:D}}}","amount_cents":{{{amountMinorUnits}}},"currency":"{{{currencyCode}}}","failure_reason":"{{{failureReason}}}"}}""";

    private sealed class WebhookTestHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client;
        private readonly string _secret;
        private readonly TimeProvider _clock;

        private WebhookTestHost(WebApplication app, HttpClient client, string secret, TimeProvider clock)
        {
            _app = app;
            _client = client;
            _secret = secret;
            _clock = clock;
        }

        public static async Task<WebhookTestHost> StartAsync(
            PaymentsIntegrationFixture fixture,
            string webhookSecret,
            bool enableCardAuthThenCapture,
            CancellationToken ct)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddLogging();
            builder.Services.AddSingleton<TimeProvider>(fixture.Clock);
            builder.Services.AddOrbitPersistence();
            builder.Services.AddPaymentsModule(fixture.ConnectionString);
            builder.Services.Configure<PaymentsOptions>(opts =>
            {
                opts.WebhookHmacSecret = webhookSecret;
                opts.EnableCardAuthThenCapture = enableCardAuthThenCapture;
            });

            WebApplication app = builder.Build();
            app.MapPaymentsEndpoints();
            await app.StartAsync(ct).ConfigureAwait(false);

            HttpClient client = new() { BaseAddress = new Uri(app.Urls.First()) };
            return new WebhookTestHost(app, client, webhookSecret, fixture.Clock);
        }

        public AsyncServiceScope CreateScope() => _app.Services.CreateAsyncScope();

        public Task<HttpResponseMessage> PostSignedWebhookAsync(string rawBody, CancellationToken ct)
        {
            string timestamp = _clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
            byte[] hash = HMACSHA512.HashData(
                Encoding.UTF8.GetBytes(_secret),
                Encoding.UTF8.GetBytes($"{timestamp}.{rawBody}"));
            string signature = "sha512=" + Convert.ToHexStringLower(hash);

            HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/payments/webhooks/provider")
            {
                Content = new StringContent(rawBody, Encoding.UTF8, "application/json"),
            };
            request.Headers.Add("X-Paymob-Timestamp", timestamp);
            request.Headers.Add("X-Paymob-Signature", signature);
            return _client.SendAsync(request, ct);
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.StopAsync(CancellationToken.None).ConfigureAwait(false);
            await _app.DisposeAsync().ConfigureAwait(false);
        }
    }
}
