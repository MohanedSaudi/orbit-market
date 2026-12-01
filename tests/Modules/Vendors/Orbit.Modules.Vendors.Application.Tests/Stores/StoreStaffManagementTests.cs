using System.Net;
using System.Net.Http.Json;

using Microsoft.Extensions.DependencyInjection;

using Orbit.Modules.Vendors.Application.Tests.Applications;
using Orbit.Modules.Vendors.Application.Tests.TestDoubles;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Domain.Stores;
using Orbit.Modules.Vendors.Presentation.Applications;
using Orbit.Modules.Vendors.Presentation.Stores;

namespace Orbit.Modules.Vendors.Application.Tests.Stores;

public sealed class StoreStaffManagementTests
{
    [Fact]
    public async Task InviteStaff_AndAccept_ScopesMembershipToTargetStoreOnly_AndPublishesStaffInvitedToOutbox()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);

        Guid ownerAId = Guid.CreateVersion7();
        Guid ownerBId = Guid.CreateVersion7();
        Guid staffUserId = Guid.CreateVersion7();
        host.IdentityApi.SeedProfile(ownerAId, "ownera@nilecrafts.eg");
        host.IdentityApi.SeedProfile(ownerBId, "ownerb@cairohome.eg");
        host.IdentityApi.SeedProfile(staffUserId, "staff@nilecrafts.eg");

        Guid storeAId = await ApproveStoreAsync(host, ownerAId, "Nile Crafts", ct);
        Guid storeBId = await ApproveStoreAsync(host, ownerBId, "Cairo Home", ct);

        using HttpRequestMessage inviteReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/stores/{storeAId:D}/staff/invitations",
            ownerAId,
            new InviteStaffRequest("staff@nilecrafts.eg", staffUserId, "Staff"),
            roles: "VendorOwner");
        using HttpResponseMessage inviteResp = await host.Client.SendAsync(inviteReq, ct);

        Assert.Equal(HttpStatusCode.Created, inviteResp.StatusCode);
        InviteStaffResponse? invited = await inviteResp.Content.ReadFromJsonAsync<InviteStaffResponse>(ct);
        Assert.NotNull(invited);
        Assert.NotEqual(Guid.Empty, invited.MemberId);

        CapturedOutboxEvent outboxEvent = Assert.Single(host.Outbox.Events, e => e.EventType == VendorEventTypes.StaffInvited);
        StaffInvitedIntegrationEvent payload = Assert.IsType<StaffInvitedIntegrationEvent>(outboxEvent.Payload);
        Assert.Equal(storeAId, payload.StoreId);
        Assert.Equal(staffUserId, payload.InvitedUserId);
        Assert.Equal("staff@nilecrafts.eg", payload.Email);
        Assert.Equal("VendorStaff", payload.RoleName);

        using (IServiceScope scope = host.Services.CreateScope())
        {
            IVendorsApi vendorsApi = scope.ServiceProvider.GetRequiredService<IVendorsApi>();
            Assert.False(await vendorsApi.IsStoreMemberAsync(storeAId, staffUserId, ct));
        }

        using HttpRequestMessage acceptReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/stores/{storeAId:D}/staff/invitations/{invited.MemberId:D}/accept",
            staffUserId,
            roles: "Buyer");
        using HttpResponseMessage acceptResp = await host.Client.SendAsync(acceptReq, ct);

        Assert.Equal(HttpStatusCode.NoContent, acceptResp.StatusCode);

        using (IServiceScope scope = host.Services.CreateScope())
        {
            IVendorsApi vendorsApi = scope.ServiceProvider.GetRequiredService<IVendorsApi>();
            Assert.True(await vendorsApi.IsStoreMemberAsync(storeAId, staffUserId, ct));
            Assert.False(await vendorsApi.IsStoreMemberAsync(storeBId, staffUserId, ct));
        }

        using HttpRequestMessage readStoreAReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Get,
            $"/api/v1/vendors/stores/{storeAId:D}",
            staffUserId,
            roles: "VendorStaff");
        using HttpResponseMessage readStoreAResp = await host.Client.SendAsync(readStoreAReq, ct);
        Assert.Equal(HttpStatusCode.OK, readStoreAResp.StatusCode);
        StoreDto? storeDto = await readStoreAResp.Content.ReadFromJsonAsync<StoreDto>(ct);
        Assert.NotNull(storeDto);
        Assert.Equal(storeAId, storeDto.Id);

        using HttpRequestMessage readStoreBReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Get,
            $"/api/v1/vendors/stores/{storeBId:D}",
            staffUserId,
            roles: "VendorStaff");
        using HttpResponseMessage readStoreBResp = await host.Client.SendAsync(readStoreBReq, ct);
        Assert.Equal(HttpStatusCode.Forbidden, readStoreBResp.StatusCode);
    }

    [Fact]
    public async Task AcceptInvitation_ByDifferentUserEmail_Returns403Forbidden()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);

        Guid ownerId = Guid.CreateVersion7();
        Guid attackerId = Guid.CreateVersion7();
        host.IdentityApi.SeedProfile(ownerId, "owner@nilecrafts.eg");
        host.IdentityApi.SeedProfile(attackerId, "attacker@example.eg");

        Guid storeId = await ApproveStoreAsync(host, ownerId, "Nile Crafts", ct);

        using HttpRequestMessage inviteReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/stores/{storeId:D}/staff/invitations",
            ownerId,
            new InviteStaffRequest("intended@nilecrafts.eg", null, "Staff"),
            roles: "VendorOwner");
        using HttpResponseMessage inviteResp = await host.Client.SendAsync(inviteReq, ct);
        Assert.Equal(HttpStatusCode.Created, inviteResp.StatusCode);
        InviteStaffResponse? invited = await inviteResp.Content.ReadFromJsonAsync<InviteStaffResponse>(ct);
        Assert.NotNull(invited);

        using HttpRequestMessage acceptReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/stores/{storeId:D}/staff/invitations/{invited.MemberId:D}/accept",
            attackerId,
            roles: "Buyer");
        using HttpResponseMessage acceptResp = await host.Client.SendAsync(acceptReq, ct);

        Assert.Equal(HttpStatusCode.Forbidden, acceptResp.StatusCode);
    }

    [Fact]
    public async Task InviteStaff_AndRemoveStaff_ByOtherStoreOwnerOrStoreStaff_Returns403Forbidden()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);

        Guid ownerAId = Guid.CreateVersion7();
        Guid ownerBId = Guid.CreateVersion7();
        host.IdentityApi.SeedProfile(ownerAId, "ownera@nilecrafts.eg");
        host.IdentityApi.SeedProfile(ownerBId, "ownerb@cairohome.eg");

        Guid storeAId = await ApproveStoreAsync(host, ownerAId, "Nile Crafts", ct);
        _ = await ApproveStoreAsync(host, ownerBId, "Cairo Home", ct);

        // Owner B owns Store B and is also invited as Staff on Store A (dual-role user).
        using HttpRequestMessage inviteBReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/stores/{storeAId:D}/staff/invitations",
            ownerAId,
            new InviteStaffRequest("ownerb@cairohome.eg", ownerBId, "Staff"),
            roles: "VendorOwner");
        using HttpResponseMessage inviteBResp = await host.Client.SendAsync(inviteBReq, ct);
        Assert.Equal(HttpStatusCode.Created, inviteBResp.StatusCode);
        InviteStaffResponse? memberB = await inviteBResp.Content.ReadFromJsonAsync<InviteStaffResponse>(ct);
        Assert.NotNull(memberB);

        using HttpRequestMessage acceptBReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/stores/{storeAId:D}/staff/invitations/{memberB.MemberId:D}/accept",
            ownerBId,
            roles: "VendorOwner");
        using HttpResponseMessage acceptBResp = await host.Client.SendAsync(acceptBReq, ct);
        Assert.Equal(HttpStatusCode.NoContent, acceptBResp.StatusCode);

        // Even though ownerBId has VendorOwner role globally and is active Staff on Store A, ownerBId cannot invite or remove on Store A.
        using HttpRequestMessage crossInviteReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/stores/{storeAId:D}/staff/invitations",
            ownerBId,
            new InviteStaffRequest("sneaky@example.eg", null, "Staff"),
            roles: "VendorOwner");
        using HttpResponseMessage crossInviteResp = await host.Client.SendAsync(crossInviteReq, ct);
        Assert.Equal(HttpStatusCode.Forbidden, crossInviteResp.StatusCode);

        using HttpRequestMessage crossRemoveReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Delete,
            $"/api/v1/vendors/stores/{storeAId:D}/staff/{memberB.MemberId:D}",
            ownerBId,
            roles: "VendorOwner");
        using HttpResponseMessage crossRemoveResp = await host.Client.SendAsync(crossRemoveReq, ct);
        Assert.Equal(HttpStatusCode.Forbidden, crossRemoveResp.StatusCode);
    }

    [Fact]
    public async Task RemoveStaff_SoleActiveOwner_Returns409Conflict_AndActiveStaff_Returns204()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);

        Guid ownerId = Guid.CreateVersion7();
        Guid staffId = Guid.CreateVersion7();
        host.IdentityApi.SeedProfile(ownerId, "owner@nilecrafts.eg");
        host.IdentityApi.SeedProfile(staffId, "staff@nilecrafts.eg");

        Guid storeId = await ApproveStoreAsync(host, ownerId, "Nile Crafts", ct);
        Store? store = await host.Stores.GetByIdAsync(StoreId.From(storeId), ct);
        Assert.NotNull(store);
        StoreMember soleOwner = Assert.Single(store.Members);

        using HttpRequestMessage removeOwnerReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Delete,
            $"/api/v1/vendors/stores/{storeId:D}/staff/{soleOwner.Id.Value:D}",
            ownerId,
            roles: "VendorOwner");
        using HttpResponseMessage removeOwnerResp = await host.Client.SendAsync(removeOwnerReq, ct);
        Assert.Equal(HttpStatusCode.Conflict, removeOwnerResp.StatusCode);

        using HttpRequestMessage inviteReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/stores/{storeId:D}/staff/invitations",
            ownerId,
            new InviteStaffRequest("staff@nilecrafts.eg", staffId, "Staff"),
            roles: "VendorOwner");
        using HttpResponseMessage inviteResp = await host.Client.SendAsync(inviteReq, ct);
        InviteStaffResponse? invited = await inviteResp.Content.ReadFromJsonAsync<InviteStaffResponse>(ct);
        Assert.NotNull(invited);

        using HttpRequestMessage acceptReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/stores/{storeId:D}/staff/invitations/{invited.MemberId:D}/accept",
            staffId,
            roles: "Buyer");
        using HttpResponseMessage acceptResp = await host.Client.SendAsync(acceptReq, ct);
        Assert.Equal(HttpStatusCode.NoContent, acceptResp.StatusCode);

        using HttpRequestMessage removeStaffReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Delete,
            $"/api/v1/vendors/stores/{storeId:D}/staff/{invited.MemberId:D}",
            ownerId,
            roles: "VendorOwner");
        using HttpResponseMessage removeStaffResp = await host.Client.SendAsync(removeStaffReq, ct);
        Assert.Equal(HttpStatusCode.NoContent, removeStaffResp.StatusCode);

        using IServiceScope scope = host.Services.CreateScope();
        IVendorsApi vendorsApi = scope.ServiceProvider.GetRequiredService<IVendorsApi>();
        Assert.False(await vendorsApi.IsStoreMemberAsync(storeId, staffId, ct));
    }

    internal static async Task<Guid> ApproveStoreAsync(
        VendorsEndpointTestHost host,
        Guid ownerUserId,
        string businessName,
        CancellationToken ct)
    {
        using HttpRequestMessage submitReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            "/api/v1/vendors/applications",
            ownerUserId,
            SubmitVendorApplicationTests.CreateCompleteRequest(businessName));
        using HttpResponseMessage submitResp = await host.Client.SendAsync(submitReq, ct);
        Assert.Equal(HttpStatusCode.Created, submitResp.StatusCode);
        SubmitVendorApplicationResponse? created = await submitResp.Content.ReadFromJsonAsync<SubmitVendorApplicationResponse>(ct);
        Assert.NotNull(created);

        Guid adminId = Guid.CreateVersion7();
        using HttpRequestMessage approveReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/applications/{created.ApplicationId:D}/approve",
            adminId,
            roles: "Admin");
        using HttpResponseMessage approveResp = await host.Client.SendAsync(approveReq, ct);
        Assert.Equal(HttpStatusCode.OK, approveResp.StatusCode);
        ApproveApplicationResponse? approved = await approveResp.Content.ReadFromJsonAsync<ApproveApplicationResponse>(ct);
        Assert.NotNull(approved);
        return approved.StoreId;
    }
}
