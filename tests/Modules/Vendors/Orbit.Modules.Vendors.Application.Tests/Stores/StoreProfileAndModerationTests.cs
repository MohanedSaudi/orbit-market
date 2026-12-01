using System.Net;

using Microsoft.Extensions.DependencyInjection;

using Orbit.Modules.Vendors.Application.Tests.Applications;
using Orbit.Modules.Vendors.Application.Tests.TestDoubles;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Domain.Stores;
using Orbit.Modules.Vendors.Presentation.Stores;

namespace Orbit.Modules.Vendors.Application.Tests.Stores;

public sealed class StoreProfileAndModerationTests
{
    [Fact]
    public async Task UpdateStoreProfile_AsStoreOwner_UpdatesStore_AndPublishesVendorProfileChangedToOutbox()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);

        Guid ownerId = Guid.CreateVersion7();
        host.IdentityApi.SeedProfile(ownerId, "owner@nilecrafts.eg");
        Guid storeId = await StoreStaffManagementTests.ApproveStoreAsync(host, ownerId, "Nile Crafts", ct);

        UpdateStoreProfileRequest request = new(
            Name: "Nile Crafts Studio",
            NameAr: "استوديو حرف النيل",
            ReturnPolicy: "14-day hassle-free returns.",
            ShippingPolicy: "Ships across Egypt within 48 hours.",
            SupportEmail: "support@nilecrafts.eg",
            SupportPhone: "+201001234567");

        using HttpRequestMessage updateReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Put,
            $"/api/v1/vendors/stores/{storeId:D}/profile",
            ownerId,
            request,
            roles: "VendorOwner");
        using HttpResponseMessage updateResp = await host.Client.SendAsync(updateReq, ct);

        Assert.Equal(HttpStatusCode.NoContent, updateResp.StatusCode);

        Store? store = await host.Stores.GetByIdAsync(StoreId.From(storeId), ct);
        Assert.NotNull(store);
        Assert.Equal("Nile Crafts Studio", store.Name);
        Assert.Equal("استوديو حرف النيل", store.NameAr);
        Assert.Equal("14-day hassle-free returns.", store.Settings.ReturnPolicy);
        Assert.Equal("Ships across Egypt within 48 hours.", store.Settings.ShippingPolicy);
        Assert.Equal("support@nilecrafts.eg", store.Settings.SupportEmail);
        Assert.Equal("+201001234567", store.Settings.SupportPhone);

        CapturedOutboxEvent outboxEvent = Assert.Single(host.Outbox.Events, e => e.EventType == VendorEventTypes.VendorProfileChanged);
        Assert.True(outboxEvent.AggregateVersion > 0);
        VendorProfileChangedIntegrationEvent payload = Assert.IsType<VendorProfileChangedIntegrationEvent>(outboxEvent.Payload);
        Assert.Equal(storeId, payload.StoreId);
        Assert.Equal("Nile Crafts Studio", payload.Name);
        Assert.Equal("استوديو حرف النيل", payload.NameAr);
    }

    [Fact]
    public async Task UpdateStoreProfile_AsOtherStoreOwner_Returns403Forbidden()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);

        Guid ownerAId = Guid.CreateVersion7();
        Guid ownerBId = Guid.CreateVersion7();
        host.IdentityApi.SeedProfile(ownerAId, "ownera@nilecrafts.eg");
        host.IdentityApi.SeedProfile(ownerBId, "ownerb@cairohome.eg");

        Guid storeAId = await StoreStaffManagementTests.ApproveStoreAsync(host, ownerAId, "Nile Crafts", ct);
        _ = await StoreStaffManagementTests.ApproveStoreAsync(host, ownerBId, "Cairo Home", ct);

        using HttpRequestMessage updateReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Put,
            $"/api/v1/vendors/stores/{storeAId:D}/profile",
            ownerBId,
            new UpdateStoreProfileRequest("Hijacked", null, null, null, null, null),
            roles: "VendorOwner");
        using HttpResponseMessage updateResp = await host.Client.SendAsync(updateReq, ct);

        Assert.Equal(HttpStatusCode.Forbidden, updateResp.StatusCode);
    }

    [Fact]
    public async Task SuspendStore_AsAdmin_SuspendsStore_InvalidatesActiveCache_AndPublishesVendorSuspendedToOutbox()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);

        Guid ownerId = Guid.CreateVersion7();
        Guid adminId = Guid.CreateVersion7();
        host.IdentityApi.SeedProfile(ownerId, "owner@nilecrafts.eg");
        Guid storeId = await StoreStaffManagementTests.ApproveStoreAsync(host, ownerId, "Nile Crafts", ct);

        using (IServiceScope scope = host.Services.CreateScope())
        {
            IVendorsApi vendorsApi = scope.ServiceProvider.GetRequiredService<IVendorsApi>();
            Assert.True(await vendorsApi.IsStoreActiveAsync(storeId, ct));
        }

        using HttpRequestMessage suspendReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/stores/{storeId:D}/suspend",
            adminId,
            new SuspendStoreRequest("Counterfeit listing investigation."),
            roles: "Admin");
        using HttpResponseMessage suspendResp = await host.Client.SendAsync(suspendReq, ct);

        Assert.Equal(HttpStatusCode.NoContent, suspendResp.StatusCode);

        Store? store = await host.Stores.GetByIdAsync(StoreId.From(storeId), ct);
        Assert.NotNull(store);
        Assert.False(store.IsActive);
        Assert.Equal("Counterfeit listing investigation.", store.SuspensionReason);

        using (IServiceScope scope = host.Services.CreateScope())
        {
            IVendorsApi vendorsApi = scope.ServiceProvider.GetRequiredService<IVendorsApi>();
            Assert.False(await vendorsApi.IsStoreActiveAsync(storeId, ct));
        }

        CapturedOutboxEvent outboxEvent = Assert.Single(host.Outbox.Events, e => e.EventType == VendorEventTypes.VendorSuspended);
        Assert.True(outboxEvent.AggregateVersion > 0);
        VendorSuspendedIntegrationEvent payload = Assert.IsType<VendorSuspendedIntegrationEvent>(outboxEvent.Payload);
        Assert.Equal(storeId, payload.StoreId);
        Assert.Equal("Counterfeit listing investigation.", payload.Reason);
    }

    [Fact]
    public async Task SuspendStore_AsNonAdmin_Returns403Forbidden_AndBlankReason_Returns400BadRequest()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);

        Guid ownerId = Guid.CreateVersion7();
        host.IdentityApi.SeedProfile(ownerId, "owner@nilecrafts.eg");
        Guid storeId = await StoreStaffManagementTests.ApproveStoreAsync(host, ownerId, "Nile Crafts", ct);

        using HttpRequestMessage ownerSuspendReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/stores/{storeId:D}/suspend",
            ownerId,
            new SuspendStoreRequest("Unauthorized attempt"),
            roles: "VendorOwner");
        using HttpResponseMessage ownerSuspendResp = await host.Client.SendAsync(ownerSuspendReq, ct);
        Assert.Equal(HttpStatusCode.Forbidden, ownerSuspendResp.StatusCode);

        using HttpRequestMessage blankReasonReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/stores/{storeId:D}/suspend",
            Guid.CreateVersion7(),
            new SuspendStoreRequest("   "),
            roles: "Admin");
        using HttpResponseMessage blankReasonResp = await host.Client.SendAsync(blankReasonReq, ct);
        Assert.Equal(HttpStatusCode.BadRequest, blankReasonResp.StatusCode);
    }

    [Fact]
    public async Task ReinstateStore_AsAdmin_ReinstatesStore_InvalidatesActiveCache_AndPublishesVendorReinstatedToOutbox()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);

        Guid ownerId = Guid.CreateVersion7();
        Guid adminId = Guid.CreateVersion7();
        host.IdentityApi.SeedProfile(ownerId, "owner@nilecrafts.eg");
        Guid storeId = await StoreStaffManagementTests.ApproveStoreAsync(host, ownerId, "Nile Crafts", ct);

        using HttpRequestMessage suspendReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/stores/{storeId:D}/suspend",
            adminId,
            new SuspendStoreRequest("Temporary hold"),
            roles: "Admin");
        using HttpResponseMessage suspendResp = await host.Client.SendAsync(suspendReq, ct);
        Assert.Equal(HttpStatusCode.NoContent, suspendResp.StatusCode);

        using (IServiceScope scope = host.Services.CreateScope())
        {
            IVendorsApi vendorsApi = scope.ServiceProvider.GetRequiredService<IVendorsApi>();
            Assert.False(await vendorsApi.IsStoreActiveAsync(storeId, ct));
        }

        host.TimeProvider.Advance(TimeSpan.FromSeconds(5));

        using HttpRequestMessage reinstateReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/stores/{storeId:D}/reinstate",
            adminId,
            roles: "Admin");
        using HttpResponseMessage reinstateResp = await host.Client.SendAsync(reinstateReq, ct);
        Assert.Equal(HttpStatusCode.NoContent, reinstateResp.StatusCode);

        Store? store = await host.Stores.GetByIdAsync(StoreId.From(storeId), ct);
        Assert.NotNull(store);
        Assert.True(store.IsActive);
        Assert.Null(store.SuspensionReason);

        using (IServiceScope scope = host.Services.CreateScope())
        {
            IVendorsApi vendorsApi = scope.ServiceProvider.GetRequiredService<IVendorsApi>();
            Assert.True(await vendorsApi.IsStoreActiveAsync(storeId, ct));
        }

        CapturedOutboxEvent outboxEvent = Assert.Single(host.Outbox.Events, e => e.EventType == VendorEventTypes.VendorReinstated);
        Assert.True(outboxEvent.AggregateVersion > 0);
        VendorReinstatedIntegrationEvent payload = Assert.IsType<VendorReinstatedIntegrationEvent>(outboxEvent.Payload);
        Assert.Equal(storeId, payload.StoreId);
    }

    [Fact]
    public async Task ReinstateStore_WhenNotSuspended_Returns409Conflict()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);

        Guid ownerId = Guid.CreateVersion7();
        host.IdentityApi.SeedProfile(ownerId, "owner@nilecrafts.eg");
        Guid storeId = await StoreStaffManagementTests.ApproveStoreAsync(host, ownerId, "Nile Crafts", ct);

        using HttpRequestMessage reinstateReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/stores/{storeId:D}/reinstate",
            Guid.CreateVersion7(),
            roles: "Admin");
        using HttpResponseMessage reinstateResp = await host.Client.SendAsync(reinstateReq, ct);

        Assert.Equal(HttpStatusCode.Conflict, reinstateResp.StatusCode);
    }
}
