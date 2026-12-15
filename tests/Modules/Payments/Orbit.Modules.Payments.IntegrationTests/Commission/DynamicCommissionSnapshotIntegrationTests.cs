using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.Commission.SetCategoryCommissionRate;
using Orbit.Modules.Payments.Application.IntegrationEventHandlers;
using Orbit.Modules.Payments.Application.Ledger.ChargeCommission;
using Orbit.Modules.Payments.Application.Ledger.GetTrialBalance;
using Orbit.Modules.Payments.Application.Ledger.GetVendorBalance;
using Orbit.Modules.Payments.Application.Ledger.ReleaseEscrow;
using Orbit.Modules.Payments.Application.PaymentIntents;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.IntegrationTests.Fixtures;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Payments.IntegrationTests.Commission;

[Collection(PaymentsIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class DynamicCommissionSnapshotIntegrationTests(PaymentsIntegrationFixture fixture)
{
    [Fact]
    public async Task DynamicRateResolution_AppliesTierProPlanAndFloor_WhileSettlingPreUpgradeOrderAtFrozenSnapshot()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid vendorId = Guid.CreateVersion7(), buyerId = Guid.CreateVersion7(), adminId = Guid.CreateVersion7();
        Guid fashionId = Guid.CreateVersion7(), groceriesId = Guid.CreateVersion7(), orderGroupId = Guid.CreateVersion7(), subOrderId = Guid.CreateVersion7();

        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            Assert.True((await dispatcher.SendAsync(new SetCategoryCommissionRateCommand(fashionId, "Fashion", 0.12m, 500, "EGP", adminId), ct)).IsSuccess);
            Assert.True((await dispatcher.SendAsync(new SetCategoryCommissionRateCommand(groceriesId, "Groceries", 0.05m, 0, "EGP", adminId), ct)).IsSuccess);

            Money captured = Money.FromMinorUnits(12_000, Currency.Egp).Value;
            PaymentIntent intent = PaymentIntent.Create(orderGroupId, buyerId, captured, PaymentMethod.Meeza, CaptureMode.CaptureAtCheckout, "pi-pre-upgrade-1", fixture.Clock).Value;
            Assert.True(intent.Capture(captured, ProviderReference.Create("paymob", "tx-pre-upgrade-1").Value, fixture.Clock).IsSuccess);
            await using IUnitOfWorkTransaction capTx = await scope.ServiceProvider.GetRequiredService<IPaymentsUnitOfWork>().BeginTransactionAsync(ct);
            await scope.ServiceProvider.GetRequiredService<IPaymentIntentRepository>().AddAsync(intent, ct);
            Assert.True((await scope.ServiceProvider.GetRequiredService<PaymentLedgerPoster>().PostCaptureAsync(intent, captured, "pre-upgrade-1", "Capture pre-upgrade", ct)).IsSuccess);
            await capTx.CommitAsync(ct);
        }

        StubOrderingApi orderingApi = new(subOrderId, orderGroupId, buyerId, vendorId, subtotal: 10_000, shipping: 2_000, frozenRate: 0.12m, fixture.Clock.GetUtcNow());
        await ConsumeAsync(new VendorTierChangedIntegrationEvent(Guid.CreateVersion7(), fixture.Clock.GetUtcNow(), vendorId, "Bronze", "Silver", 0.01m), VendorEventTypes.VendorTierChanged, 10, ct);
        await ConsumeAsync(new VendorPlanChangedIntegrationEvent(Guid.CreateVersion7(), fixture.Clock.GetUtcNow(), vendorId, "Basic", "Pro", 0.01m), VendorEventTypes.VendorPlanChanged, 10, ct);
        await ConsumeAsync(new VendorTierChangedIntegrationEvent(Guid.CreateVersion7(), fixture.Clock.GetUtcNow(), vendorId, "Silver", "Bronze", 0m), VendorEventTypes.VendorTierChanged, 5, ct);

        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IReadOnlyList<ResolvedCommissionRateDto> silverPro = await scope.ServiceProvider.GetRequiredService<IPaymentsApi>().ResolveCommissionRatesAsync(
                [new ResolveCommissionRateRequestDto(vendorId, fashionId), new ResolveCommissionRateRequestDto(vendorId, groceriesId)], ct);
            Assert.Equal(0.10m, silverPro[0].EffectiveRate);
            Assert.Equal(500L, silverPro[0].MinItemFeeMinorUnits);
            Assert.Equal(0.03m, silverPro[1].EffectiveRate);
        }

        await ConsumeAsync(new VendorTierChangedIntegrationEvent(Guid.CreateVersion7(), fixture.Clock.GetUtcNow().AddMinutes(1), vendorId, "Silver", "Gold", 0.02m), VendorEventTypes.VendorTierChanged, 20, ct);

        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IPaymentsApi api = scope.ServiceProvider.GetRequiredService<IPaymentsApi>();
            Assert.Equal(0.09m, (await api.ResolveCommissionRateAsync(new ResolveCommissionRateRequestDto(vendorId, fashionId), ct)).EffectiveRate);
            Assert.Equal(0.03m, (await api.ResolveCommissionRateAsync(new ResolveCommissionRateRequestDto(vendorId, groceriesId), ct)).EffectiveRate);

            OnReturnWindowClosedHandler handler = new(
                orderingApi,
                scope.ServiceProvider.GetRequiredService<IPaymentIntentRepository>(),
                scope.ServiceProvider.GetRequiredService<IRequestHandler<ChargeCommissionCommand, Result<Guid>>>(),
                scope.ServiceProvider.GetRequiredService<IRequestHandler<ReleaseEscrowCommand, Result<Guid>>>(),
                NullLogger<OnReturnWindowClosedHandler>.Instance);
            ReturnWindowClosedIntegrationEvent ev = new(Guid.CreateVersion7(), fixture.Clock.GetUtcNow(), subOrderId, orderGroupId, vendorId, 12_000, "EGP");
            await using IUnitOfWorkTransaction tx = await scope.ServiceProvider.GetRequiredService<IPaymentsUnitOfWork>().BeginTransactionAsync(ct);
            await handler.HandleAsync(new ConsumeContext<ReturnWindowClosedIntegrationEvent>(ev, ev.EventId, OrderingEventTypes.ReturnWindowClosed, 1, ev.OccurredAt, subOrderId.ToString("D"), 1, null, null, null, 1, 0), ct);
            await tx.CommitAsync(ct);

            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            Assert.Equal(10_800L, (await dispatcher.SendAsync(new GetVendorBalanceQuery(vendorId, "EGP"), ct)).Value!.AvailableMinorUnits);
            TrialBalanceDto trial = (await dispatcher.SendAsync(new GetTrialBalanceQuery(fixture.Clock.GetUtcNow().AddMinutes(5), "EGP"), ct)).Value;
            Assert.Equal(trial.TotalDebitsMinorUnits, trial.TotalCreditsMinorUnits);
        }
    }

    private async Task ConsumeAsync<TEvent>(TEvent ev, string eventType, long aggregateVersion, CancellationToken ct) where TEvent : class
    {
        await using AsyncServiceScope scope = fixture.CreateScope();
        await using IUnitOfWorkTransaction tx = await scope.ServiceProvider.GetRequiredService<IPaymentsUnitOfWork>().BeginTransactionAsync(ct);
        await scope.ServiceProvider.GetRequiredService<IIntegrationEventHandler<TEvent>>().HandleAsync(
            new ConsumeContext<TEvent>(ev, Guid.CreateVersion7(), eventType, 1, fixture.Clock.GetUtcNow(), Guid.CreateVersion7().ToString("D"), aggregateVersion, null, null, null, 1, 0), ct);
        await tx.CommitAsync(ct);
    }

    private sealed class StubOrderingApi(Guid subOrderId, Guid orderGroupId, Guid buyerId, Guid storeId, long subtotal, long shipping, decimal frozenRate, DateTimeOffset now) : IOrderingApi
    {
        private readonly SubOrderSummaryDto _summary = new(
            subOrderId, orderGroupId, buyerId, storeId, "Completed", subtotal, shipping, subtotal + shipping, "EGP",
            new OrderAddressDto("Buyer", "+201001234567", "12 Nile St", null, "Cairo", "EG-C", "11728", "EG"), now, now,
            [new OrderLineDto(Guid.CreateVersion7(), Guid.CreateVersion7(), "SKU-1", 1, false, new OrderLinePriceSnapshotDto(subtotal, subtotal, 0, subtotal, 0.14m, 0, frozenRate, "EGP", now))]);

        public Task<SubOrderSummaryDto?> GetSubOrderSummaryAsync(Guid id, CancellationToken ct) => Task.FromResult(id == subOrderId ? _summary : null);
        public Task<bool> HasBuyerDeliveredSkuAsync(Guid buyer, Guid sku, CancellationToken ct) => Task.FromResult(false);
    }
}
