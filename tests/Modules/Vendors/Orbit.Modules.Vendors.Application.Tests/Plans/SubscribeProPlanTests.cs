using System.Net;
using System.Net.Http.Json;

using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Plans.SubscribeProPlan;
using Orbit.Modules.Vendors.Application.Tests.TestDoubles;
using Orbit.Modules.Vendors.Contracts.Dtos;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Domain.Applications;
using Orbit.Modules.Vendors.Domain.Plans;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.Tests.Plans;

public sealed class SubscribeProPlanTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 15, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task SubscribeProPlan_ActiveStoreOwner_SubscribesAndPublishesVendorPlanChanged()
    {
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(Now, cancellationToken: TestContext.Current.CancellationToken);
        Guid ownerId = Guid.NewGuid();
        Store store = SeedStore(host, ownerId);

        using HttpRequestMessage request = CreateAuthorizedRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/stores/{store.Id.Value:D}/plan/pro",
            ownerId,
            "VendorOwner");
        using HttpResponseMessage response = await host.Client.SendAsync(request, CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        PlanSubscriptionDto? dto = await response.Content.ReadFromJsonAsync<PlanSubscriptionDto>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(dto);
        Assert.Equal(store.Id.Value, dto.StoreId);
        Assert.Equal("Pro", dto.Plan);
        Assert.Equal(49_900, dto.MonthlyFeeMinorUnits);
        Assert.Equal("EGP", dto.CurrencyCode);
        Assert.Equal(0.01m, dto.CommissionReductionRate);

        CapturedOutboxEvent outboxEvent = Assert.Single(host.Outbox.Events, e => e.EventType == VendorEventTypes.VendorPlanChanged);
        VendorPlanChangedIntegrationEvent payload = Assert.IsType<VendorPlanChangedIntegrationEvent>(outboxEvent.Payload);
        Assert.Equal(store.Id.Value, payload.StoreId);
        Assert.Equal("Basic", payload.PreviousPlan);
        Assert.Equal("Pro", payload.NewPlan);
        Assert.Equal(0.01m, payload.CommissionReductionRate);

        // Duplicate subscription returns 409 Conflict and emits no additional event.
        using HttpRequestMessage duplicate = CreateAuthorizedRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/stores/{store.Id.Value:D}/plan/pro",
            ownerId,
            "VendorOwner");
        using HttpResponseMessage duplicateResponse = await host.Client.SendAsync(duplicate, CancellationToken.None);
        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);
        Assert.Single(host.Outbox.Events, e => e.EventType == VendorEventTypes.VendorPlanChanged);
    }

    [Fact]
    public async Task SubscribeProPlan_SuspendedStoreOrNonOwner_FailsWithExpectedError()
    {
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(Now, cancellationToken: TestContext.Current.CancellationToken);
        Guid ownerId = Guid.NewGuid();
        Guid outsiderId = Guid.NewGuid();
        Store store = SeedStore(host, ownerId);

        using (IServiceScope scope = host.Services.CreateScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            Result<PlanSubscriptionDto> forbidden = await dispatcher.SendAsync(
                new SubscribeProPlanCommand(store.Id.Value, outsiderId),
                CancellationToken.None);
            Assert.True(forbidden.IsFailure);
            Assert.Equal(StoreErrors.UnauthorizedStoreAction, forbidden.Error);
        }

        Assert.True(store.Suspend("Compliance review", host.TimeProvider).IsSuccess);
        store.ClearDomainEvents();

        using (IServiceScope scope = host.Services.CreateScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            Result<PlanSubscriptionDto> suspended = await dispatcher.SendAsync(
                new SubscribeProPlanCommand(store.Id.Value, ownerId),
                CancellationToken.None);
            Assert.True(suspended.IsFailure);
            Assert.Equal(StoreErrors.StoreSuspended, suspended.Error);
        }

        Assert.Empty(host.Outbox.Events);
    }

    private static Store SeedStore(VendorsEndpointTestHost host, Guid ownerId)
    {
        Store store = Store.CreateFromApproval(
            VendorApplicationId.New(host.TimeProvider),
            ownerId,
            "owner@orbit.eg",
            "Cairo Goods",
            null,
            host.TimeProvider).Value;
        store.ClearDomainEvents();
        host.Stores.AddAsync(store, CancellationToken.None).GetAwaiter().GetResult();
        return store;
    }

    private static HttpRequestMessage CreateAuthorizedRequest(HttpMethod method, string url, Guid userId, string roles)
    {
        HttpRequestMessage message = new(method, url);
        message.Headers.Add(TestHeaderAuthHandler.UserIdHeader, userId.ToString("D"));
        message.Headers.Add(TestHeaderAuthHandler.RolesHeader, roles);
        return message;
    }
}
