using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Application.IntegrationEventHandlers;
using Orbit.Modules.Ads.Application.Wallet.TopUpAdWallet;
using Orbit.Modules.Ads.Application.Wallet.TransferFromSalesBalance;
using Orbit.Modules.Ads.Domain.Wallet;
using Orbit.Modules.Ads.Domain.Wallet.Events;
using Orbit.Modules.Ads.Infrastructure;
using Orbit.Modules.Ads.Infrastructure.Messaging;
using Orbit.Modules.Ads.Infrastructure.Wallet;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;

namespace Orbit.Modules.Ads.Application.Tests.Wallet;

public sealed class WalletUseCaseTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task TopUpAdWallet_WhenStoreActive_InitiatesPaymentAndReturnsToken()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        FakeVendorsApi vendorsApi = new();
        Guid storeId = Guid.CreateVersion7();
        vendorsApi.MarkActive(storeId);
        FakeAdTopUpPaymentGateway gateway = new();

        TopUpAdWalletCommandHandler handler = new(
            vendorsApi,
            gateway,
            clock,
            NullLogger<TopUpAdWalletCommandHandler>.Instance);

        TopUpAdWalletCommand command = new(storeId, 50_000L, "EGP", "Card", "idem-topup-1");

        Result<TopUpAdWalletResult> result = await handler.HandleAsync(command, ct);

        Assert.True(result.IsSuccess);
        Assert.NotEqual(Guid.Empty, result.Value.TopUpId);
        Assert.NotEqual(Guid.Empty, result.Value.PaymentIntentId);
        Assert.Equal(50_000L, result.Value.AmountMinorUnits);
        Assert.Equal("EGP", result.Value.CurrencyCode);
        Assert.Equal("client-secret-token", result.Value.ClientToken);
    }

    [Fact]
    public async Task TopUpAdWallet_WhenStoreInactive_ReturnsForbidden()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        FakeVendorsApi vendorsApi = new();
        FakeAdTopUpPaymentGateway gateway = new();

        TopUpAdWalletCommandHandler handler = new(
            vendorsApi,
            gateway,
            clock,
            NullLogger<TopUpAdWalletCommandHandler>.Instance);

        Result<TopUpAdWalletResult> result = await handler.HandleAsync(
            new TopUpAdWalletCommand(Guid.CreateVersion7(), 10_000L, "EGP", "Card", "idem-1"),
            ct);

        Assert.True(result.IsFailure);
        Assert.Equal(WalletErrors.StoreNotActive, result.Error);
        Assert.Equal(ErrorType.Forbidden, result.Error.Type);
    }

    [Fact]
    public async Task TopUpAdWalletValidator_RejectsInvalidInputs()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TopUpAdWalletCommandValidator validator = new();

        var invalid = await validator.ValidateAsync(
            new TopUpAdWalletCommand(Guid.Empty, 0L, "INVALID", string.Empty, string.Empty),
            ct);

        Assert.False(invalid.IsValid);
    }

    [Fact]
    public async Task OnAdTopUpPaid_WhenWalletDoesNotExist_CreatesWalletCreditsAndRaisesEvent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        InMemoryAdWalletRepository repository = new();
        OnAdTopUpPaidHandler handler = new(repository, clock, NullLogger<OnAdTopUpPaidHandler>.Instance);

        Guid storeId = Guid.CreateVersion7();
        Guid topUpId = Guid.CreateVersion7();
        Guid paymentIntentId = Guid.CreateVersion7();
        AdTopUpPaidIntegrationEvent message = new(
            Guid.CreateVersion7(),
            BaseTime,
            topUpId,
            storeId,
            75_000L,
            "EGP",
            paymentIntentId);

        ConsumeContext<AdTopUpPaidIntegrationEvent> context = new(
            message,
            message.EventId,
            PaymentsEventTypes.AdTopUpPaid,
            Version: 1,
            BaseTime,
            AggregateId: paymentIntentId.ToString("D"),
            AggregateVersion: 1,
            CorrelationId: null,
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);

        await handler.HandleAsync(context, ct);

        AdWallet? wallet = await repository.GetByStoreIdAsync(storeId, ct);
        Assert.NotNull(wallet);
        Assert.Equal(Money.FromMinorUnits(75_000L, Currency.Egp).Value, wallet.Balance);
        WalletEntry entry = Assert.Single(wallet.Entries);
        Assert.Equal(WalletEntryKind.TopUp, entry.Kind);
        Assert.Single(wallet.DomainEvents.OfType<AdWalletToppedUpDomainEvent>());
    }

    [Fact]
    public async Task OnAdTopUpPaid_WithMalformedPayload_ThrowsNonRetryableException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        InMemoryAdWalletRepository repository = new();
        OnAdTopUpPaidHandler handler = new(repository, clock, NullLogger<OnAdTopUpPaidHandler>.Instance);

        AdTopUpPaidIntegrationEvent invalid = new(
            Guid.CreateVersion7(),
            BaseTime,
            Guid.CreateVersion7(),
            Guid.Empty,
            -100L,
            "EGP",
            Guid.CreateVersion7());

        ConsumeContext<AdTopUpPaidIntegrationEvent> context = new(
            invalid,
            invalid.EventId,
            PaymentsEventTypes.AdTopUpPaid,
            Version: 1,
            BaseTime,
            AggregateId: Guid.CreateVersion7().ToString("D"),
            AggregateVersion: 1,
            CorrelationId: null,
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);

        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() => handler.HandleAsync(context, ct));
    }

    [Fact]
    public async Task PaymentsAdTopUpGateway_InitiatesAdTopUpWithPurposeAndStoreId_AndHandlesMissingPaymentsApi()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CapturingPaymentsApi paymentsApi = new();
        PaymentsAdTopUpGateway gateway = new(paymentsApi);
        Guid topUpId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Money amount = Money.FromMinorUnits(50_000L, Currency.Egp).Value;

        Result<AdTopUpInitiationResult> ok = await gateway.InitiateTopUpAsync(
            topUpId,
            storeId,
            amount,
            "Card",
            "idem-gw-1",
            ct);

        Assert.True(ok.IsSuccess);
        Assert.NotNull(paymentsApi.LastRequest);
        Assert.Equal("AdTopUp", paymentsApi.LastRequest.Purpose);
        Assert.Equal(storeId, paymentsApi.LastRequest.StoreId);
        Assert.Equal(topUpId, paymentsApi.LastRequest.OrderGroupId);
        Assert.Equal(storeId, paymentsApi.LastRequest.BuyerId);
        Assert.Equal(50_000L, paymentsApi.LastRequest.AmountMinorUnits);

        PaymentsAdTopUpGateway withoutPayments = new();
        Result<AdTopUpInitiationResult> unavailable = await withoutPayments.InitiateTopUpAsync(
            topUpId,
            storeId,
            amount,
            "Card",
            "idem-gw-2",
            ct);

        Assert.True(unavailable.IsFailure);
        Assert.Equal(WalletErrors.TopUpInitiationFailed, unavailable.Error);
    }

    [Fact]
    public void AdsConsumers_RegistersAdsOnPaymentsQueueAndOfficialAdTopUpPaidEventIdempotently()
    {
        ServiceCollection services = [];
        services.AddLogging();
        services.AddAdsConsumers();

        using ServiceProvider provider = services.BuildServiceProvider();
        ConsumerQueueRegistration? queue = provider
            .GetServices<ConsumerQueueRegistration>()
            .FirstOrDefault(r => string.Equals(r.QueueName, AdsConsumers.PaymentsQueueName, StringComparison.Ordinal));

        Assert.NotNull(queue);
        Assert.Equal("ads.on-payments", queue.QueueName);
        Assert.Equal("payments", queue.PublisherModule);
        Assert.Contains(PaymentsEventTypes.AdTopUpPaid, queue.RoutingKeys);

        // Idempotent when Payments already registered the same official CLR event type.
        IntegrationEventTypeRegistry registry = new();
        registry.Register<AdTopUpPaidIntegrationEvent>(PaymentsEventTypes.AdTopUpPaid, version: 1);
        registry.RegisterAdsIntegrationEvents();

        Assert.True(registry.TryResolve(PaymentsEventTypes.AdTopUpPaid, 1, out Type? resolved));
        Assert.Equal(typeof(AdTopUpPaidIntegrationEvent), resolved);
    }

    [Fact]
    public async Task TransferFromSalesBalance_WhenAvailable_CreditsWalletWithSalesTransferKind()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        InMemoryAdWalletRepository repository = new();
        FakeAdsUnitOfWork unitOfWork = new();
        FakeVendorsApi vendorsApi = new();
        Guid storeId = Guid.CreateVersion7();
        vendorsApi.MarkActive(storeId);
        FakeSalesBalanceTransferGateway gateway = new();

        TransferFromSalesBalanceCommandHandler handler = new(
            vendorsApi,
            gateway,
            repository,
            unitOfWork,
            clock,
            NullLogger<TransferFromSalesBalanceCommandHandler>.Instance);

        Result<TransferFromSalesBalanceResult> result = await handler.HandleAsync(
            new TransferFromSalesBalanceCommand(storeId, 120_000L, "EGP", "idem-transfer-1"),
            ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(120_000L, result.Value.NewBalanceMinorUnits);
        Assert.Equal(1, unitOfWork.FlushCalls);

        AdWallet? wallet = await repository.GetByStoreIdAsync(storeId, ct);
        Assert.NotNull(wallet);
        WalletEntry entry = Assert.Single(wallet.Entries);
        Assert.Equal(WalletEntryKind.SalesBalanceTransfer, entry.Kind);
        Assert.Single(wallet.DomainEvents.OfType<AdWalletToppedUpDomainEvent>());
    }

    [Fact]
    public async Task TransferFromSalesBalance_WhenInsufficientSalesBalance_ReturnsConflictAndDoesNotCreditWallet()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        InMemoryAdWalletRepository repository = new();
        FakeAdsUnitOfWork unitOfWork = new();
        FakeVendorsApi vendorsApi = new();
        Guid storeId = Guid.CreateVersion7();
        vendorsApi.MarkActive(storeId);
        FakeSalesBalanceTransferGateway gateway = new()
        {
            Handler = (_, _, _) => WalletErrors.SalesBalanceInsufficient,
        };

        TransferFromSalesBalanceCommandHandler handler = new(
            vendorsApi,
            gateway,
            repository,
            unitOfWork,
            clock,
            NullLogger<TransferFromSalesBalanceCommandHandler>.Instance);

        Result<TransferFromSalesBalanceResult> result = await handler.HandleAsync(
            new TransferFromSalesBalanceCommand(storeId, 500_000L, "EGP", "idem-transfer-2"),
            ct);

        Assert.True(result.IsFailure);
        Assert.Equal(WalletErrors.SalesBalanceInsufficient, result.Error);
        Assert.Empty(repository.Wallets);
    }

    private sealed class CapturingPaymentsApi : IPaymentsApi
    {
        public InitiatePaymentRequestDto? LastRequest { get; private set; }

        public Task<InitiatePaymentResultDto> InitiatePaymentAsync(
            InitiatePaymentRequestDto request,
            CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(new InitiatePaymentResultDto(
                Succeeded: true,
                PaymentIntentId: Guid.CreateVersion7(),
                CaptureMode: "CaptureAtCheckout",
                ClientToken: "client-token",
                RedirectUrl: "https://pay.orbit.test/checkout",
                ErrorCode: null,
                ErrorDescription: null));
        }

        public Task<PaymentOperationResultDto> CapturePaymentAsync(
            CapturePaymentRequestDto request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PaymentOperationResultDto> VoidAuthorizationAsync(
            VoidAuthorizationRequestDto request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PaymentOperationResultDto> RefundPaymentAsync(
            RefundPaymentRequestDto request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PaymentIntentDto?> GetPaymentIntentAsync(
            Guid paymentIntentId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<VendorBalanceDto?> GetVendorBalanceAsync(
            Guid vendorId,
            string currencyCode,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<TrialBalanceDto> GetTrialBalanceAsync(
            DateTimeOffset asOfUtc,
            string currencyCode,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
