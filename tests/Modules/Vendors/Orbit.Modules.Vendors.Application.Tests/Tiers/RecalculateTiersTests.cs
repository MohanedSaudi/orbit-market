using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Tests.TestDoubles;
using Orbit.Modules.Vendors.Application.Tiers;
using Orbit.Modules.Vendors.Application.Tiers.RecalculateTiers;
using Orbit.Modules.Vendors.Contracts.Dtos;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Domain.Applications;
using Orbit.Modules.Vendors.Domain.Stores;
using Orbit.Modules.Vendors.Domain.Tiers;

namespace Orbit.Modules.Vendors.Application.Tests.Tiers;

public sealed class RecalculateTiersTests
{
    private static readonly DateTimeOffset Month1 = new(2026, 10, 1, 2, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task RecalculateTiers_UpgradesEligibleStore_WarnsOnDowngrade_DowngradesAfterGrace_AndIsIdempotentPerMonth()
    {
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(Month1, cancellationToken: TestContext.Current.CancellationToken);
        Store store = SeedActiveStore(host);

        // Month 1: 120 completed orders + 4.5 avg rating -> qualifies for Silver immediately.
        await SeedCompletedOrdersAsync(host, store.Id, count: 120, occurredAt: Month1.AddDays(-5));
        await host.MetricEvents.RecordAsync(new VendorMetricEvent(Guid.NewGuid(), store.Id, VendorMetricKind.ReviewPublished, Month1.AddDays(-5), Rating: 5), CancellationToken.None);
        await host.MetricEvents.RecordAsync(new VendorMetricEvent(Guid.NewGuid(), store.Id, VendorMetricKind.ReviewPublished, Month1.AddDays(-4), Rating: 4), CancellationToken.None);

        Result<RecalculateTiersResultDto> run1 = await SendRecalculateAsync(host);
        Assert.True(run1.IsSuccess);
        Assert.Equal(1, run1.Value.EvaluatedCount);
        Assert.Equal(1, run1.Value.UpgradedCount);
        Assert.Equal(0, run1.Value.WarnedCount);

        VendorMetrics metrics = (await host.VendorMetrics.GetByStoreIdAsync(store.Id, CancellationToken.None))!;
        Assert.Equal(VendorTier.Silver, metrics.CurrentTier);
        CapturedOutboxEvent upgradeEvent = Assert.Single(host.Outbox.Events, e => e.EventType == VendorEventTypes.VendorTierChanged);
        VendorTierChangedIntegrationEvent upgradePayload = Assert.IsType<VendorTierChangedIntegrationEvent>(upgradeEvent.Payload);
        Assert.Equal(store.Id.Value, upgradePayload.StoreId);
        Assert.Equal("Bronze", upgradePayload.PreviousTier);
        Assert.Equal("Silver", upgradePayload.NewTier);
        Assert.Equal(0.01m, upgradePayload.CommissionReductionRate);

        // Same-month re-run must be strictly idempotent (no re-evaluation, no extra outbox events).
        Result<RecalculateTiersResultDto> duplicateSameMonth = await SendRecalculateAsync(host);
        Assert.True(duplicateSameMonth.IsSuccess);
        Assert.Equal(0, duplicateSameMonth.Value.EvaluatedCount);
        Assert.Single(host.Outbox.Events);

        // Advance >90 days so old events drop out of rolling window (now 2027-01-01):
        // Silver vendor drops below criteria -> keeps Silver for 1 grace month & receives warning.
        host.TimeProvider.Advance(TimeSpan.FromDays(92));
        Result<RecalculateTiersResultDto> warningRun = await SendRecalculateAsync(host);
        Assert.True(warningRun.IsSuccess);
        Assert.Equal(1, warningRun.Value.EvaluatedCount);
        Assert.Equal(1, warningRun.Value.WarnedCount);
        Assert.Equal(0, warningRun.Value.DowngradedCount);
        Assert.Equal(VendorTier.Silver, metrics.CurrentTier);
        Assert.True(metrics.IsInDowngradeGrace);

        CapturedOutboxEvent warningEvent = Assert.Single(host.Outbox.Events, e => e.EventType == VendorEventTypes.VendorTierDowngradeWarning);
        VendorTierDowngradeWarningIntegrationEvent warningPayload = Assert.IsType<VendorTierDowngradeWarningIntegrationEvent>(warningEvent.Payload);
        Assert.Equal(store.Id.Value, warningPayload.StoreId);
        Assert.Equal("Silver", warningPayload.CurrentTier);
        Assert.Equal("Bronze", warningPayload.QualifiedTier);

        // Advance 1 month (2027-02-01): still below criteria -> downgrades to Bronze and publishes VendorTierChanged.
        host.TimeProvider.Advance(TimeSpan.FromDays(31));
        Result<RecalculateTiersResultDto> downgradeRun = await SendRecalculateAsync(host);
        Assert.True(downgradeRun.IsSuccess);
        Assert.Equal(1, downgradeRun.Value.DowngradedCount);
        Assert.Equal(VendorTier.Bronze, metrics.CurrentTier);
        Assert.False(metrics.IsInDowngradeGrace);

        Assert.Equal(2, host.Outbox.Events.Count(e => e.EventType == VendorEventTypes.VendorTierChanged));
    }

    private static async Task<Result<RecalculateTiersResultDto>> SendRecalculateAsync(VendorsEndpointTestHost host, int batchSize = 100)
    {
        using IServiceScope scope = host.Services.CreateScope();
        IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
        return await dispatcher.SendAsync(new RecalculateTiersCommand(batchSize), CancellationToken.None);
    }

    private static Store SeedActiveStore(VendorsEndpointTestHost host)
    {
        Store store = Store.CreateFromApproval(
            VendorApplicationId.New(host.TimeProvider),
            Guid.NewGuid(),
            "owner@orbit.eg",
            "Nile Tech",
            null,
            host.TimeProvider).Value;
        store.ClearDomainEvents();
        host.Stores.AddAsync(store, CancellationToken.None).GetAwaiter().GetResult();
        return store;
    }

    private static async Task SeedCompletedOrdersAsync(VendorsEndpointTestHost host, StoreId storeId, int count, DateTimeOffset occurredAt)
    {
        for (int i = 0; i < count; i++)
        {
            await host.MetricEvents.RecordAsync(
                new VendorMetricEvent(Guid.NewGuid(), storeId, VendorMetricKind.OrderCompleted, occurredAt, SubOrderId: Guid.NewGuid()),
                CancellationToken.None);
        }
    }
}
