using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.Disputes;
using Orbit.Modules.Payments.Application.Disputes.SupportRefunds;
using Orbit.Modules.Payments.Application.Ledger;
using Orbit.Modules.Payments.Application.PaymentIntents;
using Orbit.Modules.Payments.Application.Payouts;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Domain.Commission;
using Orbit.Modules.Payments.Domain.Disputes;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.Domain.Payouts;
using Orbit.Modules.Payments.Infrastructure;
using Orbit.Modules.Payments.Infrastructure.Jobs;
using Orbit.Modules.Payments.Infrastructure.Ledger;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Payments.IntegrationTests;

public sealed class PaymentsModuleRegistrationSanityTests
{
    [Fact]
    public void AddPaymentsModule_RegistersRepositoriesApiAndEventTypes()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddOrbitPersistence();
        services.AddSingleton<IOrderingApi>(new StubOrderingApi());
        services.AddPaymentsModule("Host=localhost;Port=5432;Database=orbit_test;Username=orbit_payments");

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetService<IPaymentIntentRepository>());
        Assert.NotNull(scope.ServiceProvider.GetService<ILedgerAccountRepository>());
        Assert.NotNull(scope.ServiceProvider.GetService<IJournalEntryRepository>());
        Assert.NotNull(scope.ServiceProvider.GetService<IPaymentsApi>());
        Assert.NotNull(scope.ServiceProvider.GetService<IPaymentProviderGateway>());
        Assert.NotNull(scope.ServiceProvider.GetService<IProviderWebhookVerifier>());
        Assert.NotNull(scope.ServiceProvider.GetService<IProviderWebhookInbox>());
        Assert.NotNull(scope.ServiceProvider.GetService<IPlatformLedgerAccountProvider>());
        Assert.NotNull(scope.ServiceProvider.GetService<ISettlementLedgerAccountProvider>());
        Assert.NotNull(scope.ServiceProvider.GetService<IDisputeLedgerAccountProvider>());
        Assert.NotNull(scope.ServiceProvider.GetService<IPayoutLedgerAccountProvider>());
        Assert.NotNull(scope.ServiceProvider.GetService<IAdLedgerAccountProvider>());
        Assert.NotNull(scope.ServiceProvider.GetService<IPayoutBatchRepository>());
        Assert.NotNull(scope.ServiceProvider.GetService<IBankTransferGateway>());
        Assert.NotNull(scope.ServiceProvider.GetService<BuildPayoutBatchJob>());
        Assert.NotNull(scope.ServiceProvider.GetService<IChargebackRepository>());
        Assert.NotNull(scope.ServiceProvider.GetService<ISupportRefundRequestRepository>());
        Assert.NotNull(scope.ServiceProvider.GetService<ICategoryCommissionRateRepository>());
        Assert.NotNull(scope.ServiceProvider.GetService<IVendorCommissionProfileRepository>());
        Assert.NotNull(scope.ServiceProvider.GetService<IDisputeReadRepository>());
        Assert.NotNull(scope.ServiceProvider.GetService<SupportRefundExecutor>());
        Assert.NotNull(scope.ServiceProvider.GetService<ILedgerReadRepository>());
        Assert.NotNull(scope.ServiceProvider.GetService<PaymentLedgerPoster>());
        Assert.NotNull(scope.ServiceProvider.GetService<IIntegrationEventHandler<OrderCancelledIntegrationEvent>>());
        Assert.NotNull(scope.ServiceProvider.GetService<IIntegrationEventHandler<LineCancelledIntegrationEvent>>());
        Assert.NotNull(scope.ServiceProvider.GetService<IIntegrationEventHandler<ReturnCompletedIntegrationEvent>>());
        Assert.NotNull(scope.ServiceProvider.GetService<IIntegrationEventHandler<ReturnWindowClosedIntegrationEvent>>());
        Assert.NotNull(scope.ServiceProvider.GetService<IIntegrationEventHandler<ShipmentCreatedIntegrationEvent>>());
        Assert.NotNull(scope.ServiceProvider.GetService<IIntegrationEventHandler<VendorTierChangedIntegrationEvent>>());
        Assert.NotNull(scope.ServiceProvider.GetService<IIntegrationEventHandler<VendorPlanChangedIntegrationEvent>>());
        Assert.NotNull(scope.ServiceProvider.GetService<IIntegrationEventHandler<PlacementBookedIntegrationEvent>>());
        Assert.NotNull(scope.ServiceProvider.GetService<IIntegrationEventHandler<AdSpendSettledIntegrationEvent>>());
        Assert.Null(scope.ServiceProvider.GetService<IIntegrationEventHandler<ReturnReceivedIntegrationEvent>>());

        IntegrationEventTypeRegistry registry = new();
        registry.RegisterPaymentsIntegrationEvents();

        Assert.True(registry.IsKnownEventType(PaymentsEventTypes.PaymentAuthorized));
        Assert.True(registry.IsKnownEventType(PaymentsEventTypes.PaymentCaptured));
        Assert.True(registry.IsKnownEventType(PaymentsEventTypes.RefundIssued));
        Assert.True(registry.IsKnownEventType(PaymentsEventTypes.EscrowReleased));
        Assert.True(registry.IsKnownEventType(PaymentsEventTypes.CommissionCharged));
        Assert.True(registry.IsKnownEventType(PaymentsEventTypes.VendorBalanceCredited));
        Assert.True(registry.IsKnownEventType(PaymentsEventTypes.LedgerReversalPosted));
        Assert.True(registry.IsKnownEventType(PaymentsEventTypes.ChargebackOpened));
        Assert.True(registry.IsKnownEventType(PaymentsEventTypes.PayoutBatchBuilt));
        Assert.True(registry.IsKnownEventType(PaymentsEventTypes.PayoutBatchApproved));
        Assert.True(registry.IsKnownEventType(PaymentsEventTypes.PayoutSent));
        Assert.True(registry.IsKnownEventType(PaymentsEventTypes.PayoutFailed));
        Assert.True(registry.IsKnownEventType(PaymentsEventTypes.AdTopUpPaid));
        Assert.True(registry.IsKnownEventType(OrderingEventTypes.OrderCancelled));
        Assert.True(registry.IsKnownEventType(OrderingEventTypes.LineCancelled));
        Assert.True(registry.IsKnownEventType(OrderingEventTypes.ReturnCompleted));
        Assert.True(registry.IsKnownEventType(OrderingEventTypes.ReturnWindowClosed));
        Assert.True(registry.IsKnownEventType(FulfillmentEventTypes.ShipmentCreated));
        Assert.True(registry.IsKnownEventType(VendorEventTypes.VendorTierChanged));
        Assert.True(registry.IsKnownEventType(VendorEventTypes.VendorPlanChanged));
        Assert.True(registry.IsKnownEventType(AdsEventTypes.PlacementBooked));
        Assert.True(registry.IsKnownEventType(AdsEventTypes.AdSpendSettled));
        Assert.False(registry.IsKnownEventType(FulfillmentEventTypes.ReturnReceived));

        string triggerSql = BalanceCheckTriggerSql.LoadUpSql();
        Assert.Contains("trg_journal_lines_balance_check", triggerSql, StringComparison.Ordinal);
        Assert.Contains("trg_journal_entries_immutable", triggerSql, StringComparison.Ordinal);
    }

    private sealed class StubOrderingApi : IOrderingApi
    {
        public Task<SubOrderSummaryDto?> GetSubOrderSummaryAsync(Guid subOrderId, CancellationToken cancellationToken) =>
            Task.FromResult<SubOrderSummaryDto?>(null);

        public Task<bool> HasBuyerDeliveredSkuAsync(Guid buyerId, Guid skuId, CancellationToken cancellationToken) =>
            Task.FromResult(false);
    }
}
