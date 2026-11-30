using System.Net;
using System.Net.Http.Json;

using Orbit.Modules.Vendors.Application.Tests.TestDoubles;
using Orbit.Modules.Vendors.Contracts.Dtos;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Domain.Applications;
using Orbit.Modules.Vendors.Domain.Stores;
using Orbit.Modules.Vendors.Presentation.Applications;

namespace Orbit.Modules.Vendors.Application.Tests.Applications;

public sealed class ReviewApplicationTests
{
    [Fact]
    public async Task Approve_AsAdmin_CreatesActiveStoreWithOwner_AndPublishesVendorApprovedToOutbox()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);
        Guid applicantId = Guid.CreateVersion7();
        Guid adminId = Guid.CreateVersion7();
        host.IdentityApi.SeedProfile(applicantId, "owner@nilecrafts.eg");

        Guid applicationId = await SubmitPendingApplicationAsync(host, applicantId, "Nile Crafts", ct);

        using HttpRequestMessage approveReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/applications/{applicationId:D}/approve",
            adminId,
            roles: "Admin");
        using HttpResponseMessage approveResp = await host.Client.SendAsync(approveReq, ct);

        Assert.Equal(HttpStatusCode.OK, approveResp.StatusCode);
        ApproveApplicationResponse? approved = await approveResp.Content.ReadFromJsonAsync<ApproveApplicationResponse>(ct);
        Assert.NotNull(approved);
        Assert.NotEqual(Guid.Empty, approved.StoreId);

        Store? store = await host.Stores.GetByIdAsync(StoreId.From(approved.StoreId), ct);
        Assert.NotNull(store);
        Assert.True(store.IsActive);
        Assert.Equal("Nile Crafts", store.Name);
        Assert.True(store.IsActiveOwner(applicantId));

        VendorApplication? application = await host.Applications.GetByIdAsync(VendorApplicationId.From(applicationId), ct);
        Assert.NotNull(application);
        Assert.Equal(ApplicationStatus.Approved, application.Status);
        Assert.Equal(store.Id, application.ApprovedStoreId);
        Assert.Equal(adminId, application.ReviewedByUserId);

        CapturedOutboxEvent approvedEvent = Assert.Single(host.Outbox.Events, e => e.EventType == VendorEventTypes.VendorApproved);
        VendorApprovedIntegrationEvent payload = Assert.IsType<VendorApprovedIntegrationEvent>(approvedEvent.Payload);
        Assert.Equal(store.Id.Value, payload.StoreId);
        Assert.Equal(applicantId, payload.OwnerUserId);
        Assert.Equal(applicationId, payload.ApplicationId);
        Assert.Equal("Nile Crafts", payload.StoreName);
    }

    [Fact]
    public async Task Approve_AsNonAdmin_Returns403Forbidden()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);
        Guid applicantId = Guid.CreateVersion7();
        host.IdentityApi.SeedProfile(applicantId, "owner@example.eg");

        Guid applicationId = await SubmitPendingApplicationAsync(host, applicantId, "Cairo Home", ct);

        using HttpRequestMessage buyerApprove = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/applications/{applicationId:D}/approve",
            Guid.CreateVersion7(),
            roles: "Buyer");
        using HttpResponseMessage response = await host.Client.SendAsync(buyerApprove, ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(host.Stores.All);
    }

    [Fact]
    public async Task Approve_AlreadyApprovedApplication_Returns409Conflict()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);
        Guid applicantId = Guid.CreateVersion7();
        Guid adminId = Guid.CreateVersion7();
        host.IdentityApi.SeedProfile(applicantId, "owner2@example.eg");

        Guid applicationId = await SubmitPendingApplicationAsync(host, applicantId, "Alexandria Goods", ct);

        using HttpRequestMessage first = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/applications/{applicationId:D}/approve",
            adminId,
            roles: "Admin");
        using HttpResponseMessage firstResp = await host.Client.SendAsync(first, ct);
        Assert.Equal(HttpStatusCode.OK, firstResp.StatusCode);

        using HttpRequestMessage second = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/applications/{applicationId:D}/approve",
            adminId,
            roles: "Admin");
        using HttpResponseMessage secondResp = await host.Client.SendAsync(second, ct);

        Assert.Equal(HttpStatusCode.Conflict, secondResp.StatusCode);
        Assert.Single(host.Stores.All);
    }

    [Fact]
    public async Task Reject_AsAdminWithReason_Returns204_AndPublishesVendorRejectedToOutbox()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);
        Guid applicantId = Guid.CreateVersion7();
        Guid adminId = Guid.CreateVersion7();

        Guid applicationId = await SubmitPendingApplicationAsync(host, applicantId, "Giza Apparel", ct);

        using HttpRequestMessage rejectReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/applications/{applicationId:D}/reject",
            adminId,
            new RejectApplicationRequest("Tax card scan is expired."),
            roles: "Admin");
        using HttpResponseMessage rejectResp = await host.Client.SendAsync(rejectReq, ct);

        Assert.Equal(HttpStatusCode.NoContent, rejectResp.StatusCode);
        VendorApplication? application = await host.Applications.GetByIdAsync(VendorApplicationId.From(applicationId), ct);
        Assert.NotNull(application);
        Assert.Equal(ApplicationStatus.Rejected, application.Status);
        Assert.Equal("Tax card scan is expired.", application.RejectionReason);

        CapturedOutboxEvent rejectedEvent = Assert.Single(host.Outbox.Events, e => e.EventType == VendorEventTypes.VendorRejected);
        VendorRejectedIntegrationEvent payload = Assert.IsType<VendorRejectedIntegrationEvent>(rejectedEvent.Payload);
        Assert.Equal(applicationId, payload.ApplicationId);
        Assert.Equal(applicantId, payload.ApplicantUserId);
        Assert.Equal("Tax card scan is expired.", payload.Reason);
    }

    [Fact]
    public async Task Reject_WithBlankReason_Returns400BadRequest()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);
        Guid applicantId = Guid.CreateVersion7();
        Guid applicationId = await SubmitPendingApplicationAsync(host, applicantId, "Luxor Ceramics", ct);

        using HttpRequestMessage rejectReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/applications/{applicationId:D}/reject",
            Guid.CreateVersion7(),
            new RejectApplicationRequest("   "),
            roles: "Admin");
        using HttpResponseMessage rejectResp = await host.Client.SendAsync(rejectReq, ct);

        Assert.Equal(HttpStatusCode.BadRequest, rejectResp.StatusCode);
    }

    [Fact]
    public async Task ListPendingApplications_AdminOnly_ReturnsOnlyPendingApplications()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);
        Guid adminId = Guid.CreateVersion7();

        Guid app1 = await SubmitPendingApplicationAsync(host, Guid.CreateVersion7(), "Pending One", ct);
        Guid app2 = await SubmitPendingApplicationAsync(host, Guid.CreateVersion7(), "Will Reject", ct);

        using HttpRequestMessage rejectReq = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/vendors/applications/{app2:D}/reject",
            adminId,
            new RejectApplicationRequest("Incomplete stamp"),
            roles: "Admin");
        using HttpResponseMessage rejectResp = await host.Client.SendAsync(rejectReq, ct);
        Assert.Equal(HttpStatusCode.NoContent, rejectResp.StatusCode);

        using HttpRequestMessage buyerList = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Get,
            "/api/v1/vendors/applications/pending",
            Guid.CreateVersion7(),
            roles: "Buyer");
        using HttpResponseMessage forbidden = await host.Client.SendAsync(buyerList, ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using HttpRequestMessage adminList = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Get,
            "/api/v1/vendors/applications/pending",
            adminId,
            roles: "Admin");
        using HttpResponseMessage okResp = await host.Client.SendAsync(adminList, ct);
        Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);

        List<VendorApplicationDto>? pending = await okResp.Content.ReadFromJsonAsync<List<VendorApplicationDto>>(ct);
        Assert.NotNull(pending);
        VendorApplicationDto only = Assert.Single(pending);
        Assert.Equal(app1, only.Id);
    }

    private static async Task<Guid> SubmitPendingApplicationAsync(
        VendorsEndpointTestHost host,
        Guid applicantId,
        string businessName,
        CancellationToken ct)
    {
        using HttpRequestMessage req = SubmitVendorApplicationTests.CreateRequest(
            HttpMethod.Post,
            "/api/v1/vendors/applications",
            applicantId,
            SubmitVendorApplicationTests.CreateCompleteRequest(businessName));
        using HttpResponseMessage resp = await host.Client.SendAsync(req, ct);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        SubmitVendorApplicationResponse? created = await resp.Content.ReadFromJsonAsync<SubmitVendorApplicationResponse>(ct);
        Assert.NotNull(created);
        return created.ApplicationId;
    }
}
