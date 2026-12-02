using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.PaymentIntents;
using Orbit.Modules.Payments.Application.PublicApi;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.Infrastructure;
using Orbit.Modules.Payments.Infrastructure.Providers;
using Orbit.Modules.Payments.IntegrationTests.Fixtures;
using Orbit.Modules.Payments.Presentation;

namespace Orbit.Modules.Payments.IntegrationTests.PaymentIntents;

public sealed class PaymentsApiCommandsTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task InitiatePaymentAsync_CreatesPendingIntent_ReplaysIdempotently_AndRejectsConflictingReplay()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestHarness harness = new();
        Guid orderGroupId = Guid.CreateVersion7();
        Guid buyerId = Guid.CreateVersion7();

        InitiatePaymentRequestDto request = new(orderGroupId, buyerId, 25_000, "EGP", "Meeza", "idem-init-1");
        InitiatePaymentResultDto first = await harness.Api.InitiatePaymentAsync(request, ct);

        Assert.True(first.Succeeded);
        Assert.NotNull(first.PaymentIntentId);
        Assert.Equal("CaptureAtCheckout", first.CaptureMode);
        Assert.False(string.IsNullOrWhiteSpace(first.ClientToken));
        Assert.False(string.IsNullOrWhiteSpace(first.RedirectUrl));
        Assert.Equal(1, harness.Intents.Count);
        Assert.Equal(1, harness.UnitOfWork.CommitCount);

        // Idempotent replay with identical payload returns the same PaymentIntentId without adding a second row.
        InitiatePaymentResultDto replay = await harness.Api.InitiatePaymentAsync(request, ct);
        Assert.True(replay.Succeeded);
        Assert.Equal(first.PaymentIntentId, replay.PaymentIntentId);
        Assert.Equal(1, harness.Intents.Count);

        // Conflicting payload on the same idempotency key is rejected.
        InitiatePaymentRequestDto conflicting = request with { AmountMinorUnits = 99_999 };
        InitiatePaymentResultDto conflict = await harness.Api.InitiatePaymentAsync(conflicting, ct);
        Assert.False(conflict.Succeeded);
        Assert.Equal("Payments.IdempotencyKeyConflict", conflict.ErrorCode);
        Assert.Equal(1, harness.Intents.Count);
    }

    [Fact]
    public async Task InitiatePaymentAsync_WhenProviderFails_RollsBackAndDoesNotPersistIntent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestHarness harness = new();
        harness.Gateway.NextFailure = Error.Failure("Payments.ProviderCallFailed", "Gateway timeout");

        InitiatePaymentResultDto result = await harness.Api.InitiatePaymentAsync(
            new InitiatePaymentRequestDto(Guid.CreateVersion7(), Guid.CreateVersion7(), 10_000, "EGP", "Card", "idem-fail-1"),
            ct);

        Assert.False(result.Succeeded);
        Assert.Equal("Payments.ProviderCallFailed", result.ErrorCode);
        Assert.Equal(0, harness.UnitOfWork.CommitCount);
        Assert.Equal(0, harness.Intents.Count);
    }

    [Fact]
    public async Task CapturePaymentAsync_CapturesAuthorizedIntent_PostsBalancedJournal_AndBlocksExcessWithoutGatewayCall()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestHarness harness = new();
        PaymentIntent intent = harness.SeedAuthorizedIntent(amountMinorUnits: 30_000, txId: "paymob_tx_cap_1");

        PaymentOperationResultDto excess = await harness.Api.CapturePaymentAsync(
            new CapturePaymentRequestDto(intent.Id.Value, 30_001, "EGP", "idem-cap-excess"),
            ct);
        Assert.False(excess.Succeeded);
        Assert.Equal("Payments.CaptureExceedsAuthorized", excess.ErrorCode);
        Assert.Equal(0, harness.Gateway.CaptureCalls);

        PaymentOperationResultDto captured = await harness.Api.CapturePaymentAsync(
            new CapturePaymentRequestDto(intent.Id.Value, 12_000, "EGP", "idem-cap-1"),
            ct);
        Assert.True(captured.Succeeded);
        Assert.Equal("PartiallyCaptured", captured.Status);
        Assert.Equal(12_000, captured.CapturedAmountMinorUnits);
        Assert.Equal(1, harness.Gateway.CaptureCalls);

        Assert.Single(harness.JournalEntries.Entries);
        JournalEntry entry = harness.JournalEntries.Entries[0];
        Assert.Equal(12_000, entry.TotalDebits.MinorUnits);
        Assert.Equal(12_000, entry.TotalCredits.MinorUnits);
        Assert.Contains(entry.Lines, line => line.LedgerAccountId == harness.PlatformCashId && line.DebitMinorUnits == 12_000);
        Assert.Contains(entry.Lines, line => line.LedgerAccountId == harness.EscrowId && line.CreditMinorUnits == 12_000);
    }

    [Fact]
    public async Task VoidAuthorizationAsync_VoidsAuthorizedIntent_AndRejectsAfterCaptureWithoutGatewayCall()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestHarness harness = new();
        PaymentIntent authorized = harness.SeedAuthorizedIntent(amountMinorUnits: 15_000, txId: "paymob_tx_void_1");

        PaymentOperationResultDto voided = await harness.Api.VoidAuthorizationAsync(
            new VoidAuthorizationRequestDto(authorized.Id.Value, "Buyer cancelled before pack", "idem-void-1"),
            ct);
        Assert.True(voided.Succeeded);
        Assert.Equal("Voided", voided.Status);
        Assert.Equal(1, harness.Gateway.VoidCalls);
        Assert.Empty(harness.JournalEntries.Entries);

        PaymentIntent captured = harness.SeedCapturedIntent(amountMinorUnits: 15_000, txId: "paymob_tx_void_2");
        PaymentOperationResultDto rejected = await harness.Api.VoidAuthorizationAsync(
            new VoidAuthorizationRequestDto(captured.Id.Value, "Late cancel", "idem-void-2"),
            ct);
        Assert.False(rejected.Succeeded);
        Assert.Equal("Payments.VoidAfterCapture", rejected.ErrorCode);
        Assert.Equal(1, harness.Gateway.VoidCalls);
    }

    [Fact]
    public async Task RefundPaymentAsync_RefundsCapturedIntent_PostsBalancedEscrowDebit_AndBlocksExcessRefund()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestHarness harness = new();
        PaymentIntent captured = harness.SeedCapturedIntent(amountMinorUnits: 20_000, txId: "paymob_tx_ref_1");

        PaymentOperationResultDto excess = await harness.Api.RefundPaymentAsync(
            new RefundPaymentRequestDto(captured.Id.Value, 20_001, "EGP", "Return", "idem-ref-excess"),
            ct);
        Assert.False(excess.Succeeded);
        Assert.Equal("Payments.RefundExceedsCapture", excess.ErrorCode);
        Assert.Equal(0, harness.Gateway.RefundCalls);

        PaymentOperationResultDto refunded = await harness.Api.RefundPaymentAsync(
            new RefundPaymentRequestDto(captured.Id.Value, 8_000, "EGP", "Return completed", "idem-ref-1"),
            ct);
        Assert.True(refunded.Succeeded);
        Assert.Equal("PartiallyRefunded", refunded.Status);
        Assert.Equal(8_000, refunded.RefundedAmountMinorUnits);
        Assert.Equal(1, harness.Gateway.RefundCalls);

        Assert.Single(harness.JournalEntries.Entries);
        JournalEntry entry = harness.JournalEntries.Entries[0];
        Assert.Equal(8_000, entry.TotalDebits.MinorUnits);
        Assert.Equal(8_000, entry.TotalCredits.MinorUnits);
        Assert.Contains(entry.Lines, line => line.LedgerAccountId == harness.EscrowId && line.DebitMinorUnits == 8_000);
        Assert.Contains(entry.Lines, line => line.LedgerAccountId == harness.PlatformCashId && line.CreditMinorUnits == 8_000);
    }

    [Fact]
    public async Task ProviderWebhookEndpoint_RejectsInvalidOrStaleSignatureWith401_AndMalformedJsonWith400()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string webhookSecret = "unit-test-hmac-secret-32-bytes!!";
        MutableTimeProvider clock = new(BaseNow);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddLogging();
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.Configure<PaymentsOptions>(opts => opts.WebhookHmacSecret = webhookSecret);
        builder.Services.AddSingleton<IProviderWebhookVerifier, ProviderWebhookVerifier>();
        builder.Services.AddScoped<IPaymentsUnitOfWork, FakeUnitOfWork>();
        builder.Services.AddModuleUnitOfWork<IPaymentsUnitOfWork, IPaymentsUnitOfWork>();
        builder.Services.AddScoped<IPaymentIntentRepository, InMemoryPaymentIntentRepository>();
        builder.Services.AddScoped<IJournalEntryRepository, InMemoryJournalEntryRepository>();
        builder.Services.AddScoped<IPlatformLedgerAccountProvider>(_ => new FakePlatformLedgerAccountProvider());
        builder.Services.AddScoped<IProviderWebhookInbox, InMemoryWebhookInbox>();
        builder.Services.AddScoped<PaymentLedgerPoster>();
        builder.Services.AddOrbitDispatcher(o => o.RegisterServicesFromAssemblyContaining<IPaymentsUnitOfWork>());

        await using WebApplication app = builder.Build();
        app.MapPaymentsEndpoints();
        await app.StartAsync(ct);

        using HttpClient client = new() { BaseAddress = new Uri(app.Urls.First()) };
        string validBody = $$$"""{"event_id":"evt-auth-1","type":"captured","obj":{"id":"tx-1","special_reference":"{{{Guid.CreateVersion7()}}}","amount_cents":5000,"currency":"EGP"}}""";
        string nowTs = clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

        // Invalid signature -> 401
        using (HttpRequestMessage badSig = new(HttpMethod.Post, "/api/v1/payments/webhooks/provider"))
        {
            badSig.Content = new StringContent(validBody, Encoding.UTF8, "application/json");
            badSig.Headers.Add("X-Paymob-Timestamp", nowTs);
            badSig.Headers.Add("X-Paymob-Signature", "sha512=" + new string('0', 128));
            using HttpResponseMessage res = await client.SendAsync(badSig, ct);
            Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        }

        // Stale timestamp (>5 min) -> 401
        string staleTs = clock.GetUtcNow().AddMinutes(-6).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        using (HttpRequestMessage staleReq = new(HttpMethod.Post, "/api/v1/payments/webhooks/provider"))
        {
            staleReq.Content = new StringContent(validBody, Encoding.UTF8, "application/json");
            staleReq.Headers.Add("X-Paymob-Timestamp", staleTs);
            staleReq.Headers.Add("X-Paymob-Signature", ComputeSignature(webhookSecret, staleTs, validBody));
            using HttpResponseMessage res = await client.SendAsync(staleReq, ct);
            Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        }

        // Valid signature but malformed JSON -> 400
        const string brokenJson = "{not-valid-json";
        using (HttpRequestMessage badJson = new(HttpMethod.Post, "/api/v1/payments/webhooks/provider"))
        {
            badJson.Content = new StringContent(brokenJson, Encoding.UTF8, "application/json");
            badJson.Headers.Add("X-Paymob-Timestamp", nowTs);
            badJson.Headers.Add("X-Paymob-Signature", ComputeSignature(webhookSecret, nowTs, brokenJson));
            using HttpResponseMessage res = await client.SendAsync(badJson, ct);
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        }

        await app.StopAsync(ct);
    }

    private static string ComputeSignature(string secret, string timestamp, string rawBody)
    {
        byte[] hash = HMACSHA512.HashData(
            Encoding.UTF8.GetBytes(secret),
            Encoding.UTF8.GetBytes($"{timestamp}.{rawBody}"));
        return "sha512=" + Convert.ToHexStringLower(hash);
    }

    private sealed class TestHarness : IDisposable
    {
        private readonly ServiceProvider _provider;
        private readonly FakePlatformLedgerAccountProvider _accounts = new();

        public TestHarness()
        {
            ServiceCollection services = new();
            services.AddLogging();
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton(UnitOfWork);
            services.AddSingleton<IPaymentsUnitOfWork>(UnitOfWork);
            services.AddModuleUnitOfWork<IPaymentsUnitOfWork, IPaymentsUnitOfWork>();
            services.AddSingleton<IPaymentIntentRepository>(Intents);
            services.AddSingleton<IJournalEntryRepository>(JournalEntries);
            services.AddSingleton<IPlatformLedgerAccountProvider>(_accounts);
            services.AddSingleton<IPaymentProviderGateway>(Gateway);
            services.AddScoped<PaymentLedgerPoster>();
            services.AddScoped<IPaymentsApi, PaymentsApi>();
            services.AddOrbitDispatcher(o => o.RegisterServicesFromAssemblyContaining<IPaymentsUnitOfWork>());

            _provider = services.BuildServiceProvider();
            Api = _provider.GetRequiredService<IPaymentsApi>();
        }

        public MutableTimeProvider Clock { get; } = new(BaseNow);

        public FakeUnitOfWork UnitOfWork { get; } = new();

        public InMemoryPaymentIntentRepository Intents { get; } = new();

        public InMemoryJournalEntryRepository JournalEntries { get; } = new();

        public FakePaymentProviderGateway Gateway { get; } = new();

        public IPaymentsApi Api { get; }

        public LedgerAccountId PlatformCashId => _accounts.PlatformCashId;

        public LedgerAccountId EscrowId => _accounts.EscrowId;

        public PaymentIntent SeedAuthorizedIntent(long amountMinorUnits, string txId)
        {
            PaymentIntent intent = PaymentIntent.Create(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                Money.FromMinorUnits(amountMinorUnits, Currency.Egp).Value,
                PaymentMethod.Card,
                CaptureMode.AuthThenCapture,
                $"idem-seed-{Guid.NewGuid():N}",
                Clock).Value;
            intent.Authorize(ProviderReference.Create("paymob", txId).Value, Clock);
            Intents.Seed(intent);
            return intent;
        }

        public PaymentIntent SeedCapturedIntent(long amountMinorUnits, string txId)
        {
            PaymentIntent intent = PaymentIntent.Create(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                Money.FromMinorUnits(amountMinorUnits, Currency.Egp).Value,
                PaymentMethod.Meeza,
                CaptureMode.CaptureAtCheckout,
                $"idem-seed-{Guid.NewGuid():N}",
                Clock).Value;
            intent.Capture(
                Money.FromMinorUnits(amountMinorUnits, Currency.Egp).Value,
                ProviderReference.Create("paymob", txId).Value,
                Clock);
            Intents.Seed(intent);
            return intent;
        }

        public void Dispose() => _provider.Dispose();
    }

    private sealed class FakeUnitOfWork : IPaymentsUnitOfWork
    {
        public int CommitCount { get; private set; }

        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<IUnitOfWorkTransaction>(new FakeTx(this));
        }

        private sealed class FakeTx(FakeUnitOfWork owner) : IUnitOfWorkTransaction
        {
            public Task CommitAsync(CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                owner.CommitCount++;
                return Task.CompletedTask;
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class InMemoryPaymentIntentRepository : IPaymentIntentRepository
    {
        private readonly Dictionary<PaymentIntentId, PaymentIntent> _byId = [];

        public int Count => _byId.Count;

        public void Seed(PaymentIntent intent) => _byId[intent.Id] = intent;

        public Task<PaymentIntent?> GetByIdAsync(PaymentIntentId id, CancellationToken cancellationToken) =>
            Task.FromResult(_byId.GetValueOrDefault(id));

        public Task<PaymentIntent?> GetByOrderGroupIdAsync(Guid orderGroupId, CancellationToken cancellationToken) =>
            Task.FromResult(_byId.Values.FirstOrDefault(x => x.OrderGroupId == orderGroupId));

        public Task<PaymentIntent?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(_byId.Values.FirstOrDefault(x => string.Equals(x.IdempotencyKey, idempotencyKey, StringComparison.Ordinal)));

        public Task AddAsync(PaymentIntent paymentIntent, CancellationToken cancellationToken)
        {
            _byId[paymentIntent.Id] = paymentIntent;
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryJournalEntryRepository : IJournalEntryRepository
    {
        public List<JournalEntry> Entries { get; } = [];

        public Task<JournalEntry?> GetByIdAsync(JournalEntryId id, CancellationToken cancellationToken) =>
            Task.FromResult(Entries.FirstOrDefault(x => x.Id == id));

        public Task<JournalEntry?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(Entries.FirstOrDefault(x => string.Equals(x.IdempotencyKey, idempotencyKey, StringComparison.Ordinal)));

        public Task<bool> ExistsReversalForAsync(JournalEntryId originalEntryId, CancellationToken cancellationToken) =>
            Task.FromResult(Entries.Any(x => x.ReversedEntryId == originalEntryId));

        public Task AddAsync(JournalEntry entry, CancellationToken cancellationToken)
        {
            Entries.Add(entry);
            return Task.CompletedTask;
        }
    }

    private sealed class FakePlatformLedgerAccountProvider : IPlatformLedgerAccountProvider
    {
        public LedgerAccountId PlatformCashId { get; } = LedgerAccountId.From(Guid.CreateVersion7());

        public LedgerAccountId EscrowId { get; } = LedgerAccountId.From(Guid.CreateVersion7());

        public Task<PlatformLedgerAccounts> GetCaptureAndRefundAccountsAsync(
            Currency currency,
            CancellationToken cancellationToken) =>
            Task.FromResult(new PlatformLedgerAccounts(PlatformCashId, EscrowId));
    }

    private sealed class InMemoryWebhookInbox : IProviderWebhookInbox
    {
        private readonly HashSet<string> _seen = new(StringComparer.Ordinal);

        public Task<WebhookInboxAcquireOutcome> TryAcquireAsync(
            VerifiedProviderWebhook webhook,
            string rawPayload,
            CancellationToken cancellationToken)
        {
            string key = $"{webhook.ProviderName}:{webhook.ProviderEventId}";
            return Task.FromResult(_seen.Add(key) ? WebhookInboxAcquireOutcome.Acquired : WebhookInboxAcquireOutcome.Duplicate);
        }
    }

    private sealed class FakePaymentProviderGateway : IPaymentProviderGateway
    {
        public string ProviderName => "paymob";

        public Error? NextFailure { get; set; }

        public int CaptureCalls { get; private set; }

        public int VoidCalls { get; private set; }

        public int RefundCalls { get; private set; }

        public CaptureMode ResolveCaptureMode(PaymentMethod paymentMethod) =>
            paymentMethod == PaymentMethod.Card ? CaptureMode.AuthThenCapture : CaptureMode.CaptureAtCheckout;

        public Task<Result<ProviderInitiationResult>> InitiatePaymentAsync(
            ProviderInitiatePaymentRequest request,
            CancellationToken cancellationToken)
        {
            if (NextFailure is not null)
            {
                return Task.FromResult(Result.Failure<ProviderInitiationResult>(NextFailure));
            }

            CaptureMode mode = ResolveCaptureMode(request.PaymentMethod);
            return Task.FromResult(Result.Success(new ProviderInitiationResult(
                ProviderReference.Create(ProviderName, $"tx_{request.PaymentIntentId.Value:N}").Value,
                mode,
                $"cs_{request.PaymentIntentId.Value:N}",
                $"https://accept.paymob.com/unifiedcheckout/?clientSecret=cs_{request.PaymentIntentId.Value:N}",
                request.IdempotencyKey)));
        }

        public Task<Result<ProviderOperationResult>> CapturePaymentAsync(
            ProviderCapturePaymentRequest request,
            CancellationToken cancellationToken)
        {
            CaptureCalls++;
            return NextFailure is not null
                ? Task.FromResult(Result.Failure<ProviderOperationResult>(NextFailure))
                : Task.FromResult(Result.Success(new ProviderOperationResult(request.ProviderReference, request.IdempotencyKey)));
        }

        public Task<Result<ProviderOperationResult>> VoidAuthorizationAsync(
            ProviderVoidPaymentRequest request,
            CancellationToken cancellationToken)
        {
            VoidCalls++;
            return NextFailure is not null
                ? Task.FromResult(Result.Failure<ProviderOperationResult>(NextFailure))
                : Task.FromResult(Result.Success(new ProviderOperationResult(request.ProviderReference, request.IdempotencyKey)));
        }

        public Task<Result<ProviderOperationResult>> RefundPaymentAsync(
            ProviderRefundPaymentRequest request,
            CancellationToken cancellationToken)
        {
            RefundCalls++;
            return NextFailure is not null
                ? Task.FromResult(Result.Failure<ProviderOperationResult>(NextFailure))
                : Task.FromResult(Result.Success(new ProviderOperationResult(request.ProviderReference, request.IdempotencyKey)));
        }
    }
}
