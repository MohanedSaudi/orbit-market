using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.Ledger;
using Orbit.Modules.Payments.Application.PaymentIntents;
using Orbit.Modules.Payments.Application.PublicApi;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.Ledger.Events;
using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.Domain.PaymentIntents.Events;
using Orbit.Modules.Payments.Infrastructure.Messaging;
using Orbit.Modules.Payments.IntegrationTests.Fixtures;

namespace Orbit.Modules.Payments.IntegrationTests.PaymentIntents;

public sealed class AdTopUpFlowTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void OutboxEventMapper_MapsAdTopUpPaymentCapturedDomainEvent_ToOfficialAdTopUpPaidIntegrationEvent()
    {
        MutableTimeProvider clock = new(BaseNow);
        Guid topUpId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        PaymentIntentId paymentIntentId = PaymentIntentId.New(clock);
        Money amount = Money.FromMinorUnits(42_500, Currency.Egp).Value;

        AdTopUpPaymentCapturedDomainEvent domainEvent = new(
            paymentIntentId,
            topUpId,
            storeId,
            amount,
            ProviderReference.Create("paymob", "tx-ad-1").Value,
            clock);

        PaymentsOutboxEventMapper mapper = new();
        OutboxEventDescriptor? descriptor = mapper.Map(domainEvent);

        Assert.NotNull(descriptor);
        Assert.Equal(PaymentsEventTypes.AdTopUpPaid, descriptor.EventType);
        AdTopUpPaidIntegrationEvent integrationEvent = Assert.IsType<AdTopUpPaidIntegrationEvent>(descriptor.Payload);
        Assert.Equal(domainEvent.EventId, integrationEvent.EventId);
        Assert.Equal(topUpId, integrationEvent.TopUpId);
        Assert.Equal(storeId, integrationEvent.StoreId);
        Assert.Equal(42_500L, integrationEvent.AmountMinorUnits);
        Assert.Equal("EGP", integrationEvent.CurrencyCode);
        Assert.Equal(paymentIntentId.Value, integrationEvent.PaymentIntentId);
    }

    [Fact]
    public async Task InitiateAndCaptureAdTopUp_ForcesCaptureAtCheckout_PostsAdWalletLiability_AndEmitsSingleAdTopUpPaidEvent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();
        Guid topUpId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();

        InitiatePaymentRequestDto request = new(
            OrderGroupId: topUpId,
            BuyerId: storeId,
            AmountMinorUnits: 50_000,
            CurrencyCode: "EGP",
            PaymentMethod: "Card",
            IdempotencyKey: "idem-ad-topup-1",
            Purpose: "AdTopUp",
            StoreId: storeId);

        InitiatePaymentResultDto initiated = await h.Api.InitiatePaymentAsync(request, ct);

        Assert.True(initiated.Succeeded);
        Assert.NotNull(initiated.PaymentIntentId);
        Assert.Equal("CaptureAtCheckout", initiated.CaptureMode);

        PaymentIntent stored = Assert.Single(h.Intents.Items);
        Assert.Equal(PaymentPurpose.AdTopUp, stored.Purpose);
        Assert.Equal(storeId, stored.StoreId);
        Assert.Equal(CaptureMode.CaptureAtCheckout, stored.CaptureMode);

        // Conflicting replay with different purpose or storeId is rejected.
        InitiatePaymentResultDto purposeConflict = await h.Api.InitiatePaymentAsync(
            request with { Purpose = "OrderCheckout", StoreId = null },
            ct);
        Assert.False(purposeConflict.Succeeded);
        Assert.Equal("Payments.IdempotencyKeyConflict", purposeConflict.ErrorCode);

        // Seed provider reference as webhook would supply and capture full amount.
        stored.Authorize(ProviderReference.Create("paymob", "tx-ad-capture-1").Value, h.Clock);
        PaymentOperationResultDto captured = await h.Api.CapturePaymentAsync(
            new CapturePaymentRequestDto(stored.Id.Value, 50_000, "EGP", "idem-ad-cap-1"),
            ct);

        Assert.True(captured.Succeeded);
        Assert.Equal("Captured", captured.Status);

        JournalEntry entry = Assert.Single(h.JournalEntries.Entries);
        Assert.Equal("AdTopUp", entry.ReferenceType);
        Assert.Equal(topUpId.ToString("D"), entry.ReferenceId);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == h.Accounts.PlatformCashId && l.DebitMinorUnits == 50_000);
        Assert.Contains(entry.Lines, l => l.LedgerAccountId == h.Accounts.AdWalletLiabilityId && l.CreditMinorUnits == 50_000);
        Assert.DoesNotContain(entry.Lines, l => l.LedgerAccountId == h.Accounts.EscrowId);

        // Exactly ONE AdTopUpPaid domain event across PaymentIntent + JournalEntry (no duplicate!).
        Assert.Empty(entry.DomainEvents.OfType<AdTopUpPaidDomainEvent>());
        AdTopUpPaymentCapturedDomainEvent topUpEvent = Assert.Single(
            stored.DomainEvents.OfType<AdTopUpPaymentCapturedDomainEvent>());
        Assert.Equal(topUpId, topUpEvent.TopUpId);
        Assert.Equal(storeId, topUpEvent.StoreId);
        Assert.Equal(50_000L, topUpEvent.Amount.MinorUnits);
        Assert.Empty(stored.DomainEvents.OfType<PaymentCapturedDomainEvent>());
    }

    [Fact]
    public async Task InitiateAdTopUp_WithMissingStoreIdOrUnsupportedPurpose_ReturnsValidationError()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using Harness h = new();

        InitiatePaymentResultDto missingStore = await h.Api.InitiatePaymentAsync(
            new InitiatePaymentRequestDto(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                10_000,
                "EGP",
                "Card",
                "idem-missing-store",
                Purpose: "AdTopUp",
                StoreId: null),
            ct);

        Assert.False(missingStore.Succeeded);
        Assert.NotNull(missingStore.ErrorCode);

        InitiatePaymentResultDto badPurpose = await h.Api.InitiatePaymentAsync(
            new InitiatePaymentRequestDto(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                10_000,
                "EGP",
                "Card",
                "idem-bad-purpose",
                Purpose: "Mystery",
                StoreId: Guid.CreateVersion7()),
            ct);

        Assert.False(badPurpose.Succeeded);
        Assert.NotNull(badPurpose.ErrorCode);
        Assert.Empty(h.Intents.Items);
    }

    private sealed class Harness : IDisposable
    {
        private readonly ServiceProvider _provider;

        public Harness()
        {
            ServiceCollection services = new();
            services.AddLogging();
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<IPaymentsUnitOfWork, FakeUnitOfWork>();
            services.AddModuleUnitOfWork<IPaymentsUnitOfWork, IPaymentsUnitOfWork>();
            services.AddSingleton<IPaymentIntentRepository>(Intents);
            services.AddSingleton<IJournalEntryRepository>(JournalEntries);
            services.AddSingleton<IPlatformLedgerAccountProvider>(Accounts);
            services.AddSingleton<IAdLedgerAccountProvider>(Accounts);
            services.AddSingleton<IPaymentProviderGateway>(Gateway);
            services.AddScoped<PaymentLedgerPoster>();
            services.AddScoped<IPaymentsApi, PaymentsApi>();
            services.AddOrbitDispatcher(o => o.RegisterServicesFromAssemblyContaining<IPaymentsUnitOfWork>());

            _provider = services.BuildServiceProvider();
            Api = _provider.GetRequiredService<IPaymentsApi>();
        }

        public MutableTimeProvider Clock { get; } = new(BaseNow);

        public InMemoryPaymentIntentRepository Intents { get; } = new();

        public InMemoryJournalEntryRepository JournalEntries { get; } = new();

        public FakeLedgerAccountProvider Accounts { get; } = new();

        public FakeGateway Gateway { get; } = new();

        public IPaymentsApi Api { get; }

        public void Dispose() => _provider.Dispose();
    }

    private sealed class FakeUnitOfWork : IPaymentsUnitOfWork
    {
        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IUnitOfWorkTransaction>(new FakeTx());

        private sealed class FakeTx : IUnitOfWorkTransaction
        {
            public Task CommitAsync(CancellationToken cancellationToken) => Task.CompletedTask;

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class InMemoryPaymentIntentRepository : IPaymentIntentRepository
    {
        public List<PaymentIntent> Items { get; } = [];

        public Task<PaymentIntent?> GetByIdAsync(PaymentIntentId id, CancellationToken cancellationToken) =>
            Task.FromResult(Items.FirstOrDefault(x => x.Id == id));

        public Task<PaymentIntent?> GetByOrderGroupIdAsync(Guid orderGroupId, CancellationToken cancellationToken) =>
            Task.FromResult(Items.FirstOrDefault(x => x.OrderGroupId == orderGroupId));

        public Task<PaymentIntent?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(Items.FirstOrDefault(x => string.Equals(x.IdempotencyKey, idempotencyKey, StringComparison.Ordinal)));

        public Task AddAsync(PaymentIntent paymentIntent, CancellationToken cancellationToken)
        {
            Items.Add(paymentIntent);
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

    private sealed class FakeLedgerAccountProvider : IPlatformLedgerAccountProvider, IAdLedgerAccountProvider
    {
        public LedgerAccountId PlatformCashId { get; } = LedgerAccountId.From(Guid.CreateVersion7());

        public LedgerAccountId EscrowId { get; } = LedgerAccountId.From(Guid.CreateVersion7());

        public LedgerAccountId AdWalletLiabilityId { get; } = LedgerAccountId.From(Guid.CreateVersion7());

        public LedgerAccountId AdRevenueId { get; } = LedgerAccountId.From(Guid.CreateVersion7());

        public Task<PlatformLedgerAccounts> GetCaptureAndRefundAccountsAsync(Currency currency, CancellationToken cancellationToken) =>
            Task.FromResult(new PlatformLedgerAccounts(PlatformCashId, EscrowId));

        public Task<AdLedgerAccounts> GetAdAccountsAsync(Guid storeId, Currency currency, CancellationToken cancellationToken) =>
            Task.FromResult(new AdLedgerAccounts(PlatformCashId, AdWalletLiabilityId, AdRevenueId));
    }

    private sealed class FakeGateway : IPaymentProviderGateway
    {
        public string ProviderName => "paymob";

        public CaptureMode ResolveCaptureMode(PaymentMethod paymentMethod) =>
            paymentMethod == PaymentMethod.Card ? CaptureMode.AuthThenCapture : CaptureMode.CaptureAtCheckout;

        public Task<Result<ProviderInitiationResult>> InitiatePaymentAsync(
            ProviderInitiatePaymentRequest request,
            CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new ProviderInitiationResult(
                ProviderReference.Create(ProviderName, $"tx_{request.PaymentIntentId.Value:N}").Value,
                ResolveCaptureMode(request.PaymentMethod),
                $"cs_{request.PaymentIntentId.Value:N}",
                $"https://accept.paymob.com/unifiedcheckout/?clientSecret=cs_{request.PaymentIntentId.Value:N}",
                request.IdempotencyKey)));

        public Task<Result<ProviderOperationResult>> CapturePaymentAsync(
            ProviderCapturePaymentRequest request,
            CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new ProviderOperationResult(request.ProviderReference, request.IdempotencyKey)));

        public Task<Result<ProviderOperationResult>> VoidAuthorizationAsync(
            ProviderVoidPaymentRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<ProviderOperationResult>> RefundPaymentAsync(
            ProviderRefundPaymentRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
