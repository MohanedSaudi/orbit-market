using System.Net;
using System.Net.Http.Json;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Tests.TestDoubles;
using Orbit.Modules.Vendors.Contracts.Dtos;
using Orbit.Modules.Vendors.Domain.Applications;
using Orbit.Modules.Vendors.Domain.Plans;
using Orbit.Modules.Vendors.Domain.Stores;
using Orbit.Modules.Vendors.Domain.Tiers;

namespace Orbit.Modules.Vendors.Application.Tests.Tiers;

public sealed class GetVendorTierPlanTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task GetTierPlan_AuthAndNotFound_ReturnsExpectedStatusCodes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(Now, cancellationToken: ct);
        Store store = await SeedStoreAsync(host);
        Guid outsiderId = Guid.CreateVersion7(Now);
        Guid adminId = Guid.CreateVersion7(Now);

        using HttpResponseMessage unauth = await host.Client.GetAsync($"/api/v1/vendors/stores/{store.Id.Value}/tier-plan", ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        using HttpRequestMessage outsiderReq = new(HttpMethod.Get, $"/api/v1/vendors/stores/{store.Id.Value}/tier-plan");
        outsiderReq.Headers.Add(TestHeaderAuthHandler.UserIdHeader, outsiderId.ToString("D"));
        outsiderReq.Headers.Add(TestHeaderAuthHandler.RolesHeader, "Buyer");
        using HttpResponseMessage forbidden = await host.Client.SendAsync(outsiderReq, ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using HttpRequestMessage missingReq = new(HttpMethod.Get, $"/api/v1/vendors/stores/{Guid.CreateVersion7(Now)}/tier-plan");
        missingReq.Headers.Add(TestHeaderAuthHandler.UserIdHeader, adminId.ToString("D"));
        missingReq.Headers.Add(TestHeaderAuthHandler.RolesHeader, "Admin");
        using HttpResponseMessage notFound = await host.Client.SendAsync(missingReq, ct);
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
    }

    [Fact]
    public async Task GetTierPlan_NewStoreWithoutMetricsOrSubscription_ReturnsBronzeAndFreeDefaults()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(Now, cancellationToken: ct);
        Guid ownerId = Guid.CreateVersion7(Now);
        Store store = await SeedStoreAsync(host, ownerId);

        using HttpRequestMessage req = new(HttpMethod.Get, $"/api/v1/vendors/stores/{store.Id.Value}/tier-plan");
        req.Headers.Add(TestHeaderAuthHandler.UserIdHeader, ownerId.ToString("D"));
        req.Headers.Add(TestHeaderAuthHandler.RolesHeader, "VendorOwner");
        using HttpResponseMessage resp = await host.Client.SendAsync(req, ct);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        VendorTierPlanDto? dto = await resp.Content.ReadFromJsonAsync<VendorTierPlanDto>(ct);
        Assert.NotNull(dto);
        Assert.Equal(store.Id.Value, dto.StoreId);
        Assert.Equal("Bronze", dto.CurrentTier);
        Assert.Equal(90, dto.Metrics.WindowDays);
        Assert.Equal(Now, dto.Metrics.WindowEnd);
        Assert.Equal(Now.AddDays(-90), dto.Metrics.WindowStart);
        Assert.Equal(0, dto.Metrics.CompletedOrders);
        Assert.Null(dto.GraceWarning);
        Assert.Equal("Free", dto.Subscription.Plan);
        Assert.Null(dto.Subscription.MonthlyFeeMinorUnits);
        Assert.Equal("EGP", dto.Subscription.CurrencyCode);
        Assert.Equal(0m, dto.Subscription.CommissionReductionRate);
        Assert.Equal(0.03m, dto.Commission.GlobalFloorRate);
        Assert.Equal(0.10m, dto.Commission.CategoryBaseRate);
        Assert.Equal(0m, dto.Commission.TierReductionRate);
        Assert.Equal(0m, dto.Commission.PlanReductionRate);
        Assert.Equal(0.10m, dto.Commission.EffectiveRate);
        Assert.Equal(49_900, dto.ProMonthlyFeeMinorUnits);
        Assert.Equal("EGP", dto.ProCurrencyCode);
        Assert.Equal(0.01m, dto.ProCommissionReductionRate);
        Assert.Equal(100, dto.SilverThresholds.MinCompletedOrders);
        Assert.Equal(500, dto.GoldThresholds.MinCompletedOrders);
    }

    [Fact]
    public async Task GetTierPlan_SilverWithGraceWarningAndProPlan_ReturnsExactBreakdown()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(Now, cancellationToken: ct);
        Guid ownerId = Guid.CreateVersion7(Now);
        Store store = await SeedStoreAsync(host, ownerId);

        VendorMetrics metrics = VendorMetrics.CreateForStore(store.Id, host.TimeProvider).Value;
        RollingMetricsSnapshot silverSnap = RollingMetricsSnapshot.Create(Now.AddMonths(-1), 200, 2, 1, 1, 4.5m).Value;
        Assert.True(metrics.EvaluateTier(silverSnap, TierPolicy.Default, host.TimeProvider).IsSuccess);
        metrics.ClearDomainEvents();

        host.TimeProvider.Advance(TimeSpan.FromDays(30));
        RollingMetricsSnapshot bronzeSnap = RollingMetricsSnapshot.Create(host.TimeProvider.GetUtcNow(), 10, 0, 0, 0, 4.0m).Value;
        Assert.True(metrics.EvaluateTier(bronzeSnap, TierPolicy.Default, host.TimeProvider).IsSuccess);
        await host.VendorMetrics.AddAsync(metrics, ct);

        PlanSubscription subscription = PlanSubscription.CreateDefault(store.Id, host.TimeProvider).Value;
        Assert.True(subscription.SubscribePro(Money.FromMinorUnits(49_900, Currency.Egp).Value, host.TimeProvider, 0.01m).IsSuccess);
        subscription.ClearDomainEvents();
        await host.PlanSubscriptions.AddAsync(subscription, ct);

        using HttpRequestMessage req = new(HttpMethod.Get, $"/api/v1/vendors/stores/{store.Id.Value}/tier-plan");
        req.Headers.Add(TestHeaderAuthHandler.UserIdHeader, ownerId.ToString("D"));
        req.Headers.Add(TestHeaderAuthHandler.RolesHeader, "VendorOwner");
        using HttpResponseMessage resp = await host.Client.SendAsync(req, ct);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        VendorTierPlanDto? dto = await resp.Content.ReadFromJsonAsync<VendorTierPlanDto>(ct);
        Assert.NotNull(dto);
        Assert.Equal("Silver", dto.CurrentTier);
        Assert.Equal(10, dto.Metrics.CompletedOrders);
        Assert.NotNull(dto.GraceWarning);
        Assert.Equal("Bronze", dto.GraceWarning.PendingDowngradeTier);
        Assert.Equal("Bronze", dto.GraceWarning.QualifiedTier);
        Assert.Equal("Pro", dto.Subscription.Plan);
        Assert.Equal(49_900, dto.Subscription.MonthlyFeeMinorUnits);
        Assert.Equal(0.01m, dto.Commission.TierReductionRate);
        Assert.Equal(0.01m, dto.Commission.PlanReductionRate);
        Assert.Equal(0.08m, dto.Commission.EffectiveRate);
    }

    private static async Task<Store> SeedStoreAsync(VendorsEndpointTestHost host, Guid? ownerUserId = null)
    {
        Store store = Store.CreateFromApproval(
            VendorApplicationId.New(host.TimeProvider),
            ownerUserId ?? Guid.CreateVersion7(Now),
            "owner@orbit.eg",
            "Nile Tech",
            "نايل تك",
            host.TimeProvider).Value;
        store.ClearDomainEvents();
        await host.Stores.AddAsync(store, CancellationToken.None);
        return store;
    }
}
