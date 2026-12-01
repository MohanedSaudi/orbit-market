using System.Net;

using Orbit.Modules.Catalog.Application.Tests.TestDoubles;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Catalog.Domain.Products;
using Orbit.Modules.Catalog.Presentation.Products;

namespace Orbit.Modules.Catalog.Application.Tests.Products;

public sealed class ProductModerationTests
{
    [Fact]
    public async Task ApproveUpdateAndUnpublish_PublishesOrderedOutboxEventsWithMonotonicAggregateVersion()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using CatalogEndpointTestHost host = await CatalogEndpointTestHost.CreateAsync(cancellationToken: ct);

        Guid adminId = Guid.CreateVersion7();
        Guid moderatorId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();
        host.VendorsApi.SeedStore(storeId, isActive: true, vendorId);

        Guid categoryId = await ProductDraftAndSubmitTests.SeedElectronicsCategoryAsync(host, adminId, ct);
        ProductSummaryDto created = await ProductDraftAndSubmitTests.CreateValidDraftAsync(
            host, storeId, categoryId, vendorId, "nile-phone-1", ct);

        // Submit
        using (HttpRequestMessage submitReq = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post, $"/api/v1/catalog/products/{created.ProductId:D}/submit", vendorId, roles: "VendorOwner"))
        using (HttpResponseMessage submitResp = await host.Client.SendAsync(submitReq, ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, submitResp.StatusCode);
        }

        // Advance clock and Approve as Moderator
        host.TimeProvider.Advance(TimeSpan.FromSeconds(5));
        using (HttpRequestMessage approveReq = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post, $"/api/v1/catalog/products/{created.ProductId:D}/approve", moderatorId, roles: "Moderator"))
        using (HttpResponseMessage approveResp = await host.Client.SendAsync(approveReq, ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, approveResp.StatusCode);
        }

        Product? published = await host.Products.GetByIdAsync(ProductId.From(created.ProductId), ct);
        Assert.NotNull(published);
        Assert.Equal(ProductStatus.Published, published.Status);
        Assert.Equal(moderatorId, published.ReviewedByUserId);

        CapturedOutboxEvent publishedEvent = Assert.Single(host.Outbox.Events, e => e.EventType == CatalogEventTypes.ProductPublished);
        ProductPublishedIntegrationEvent publishedPayload = Assert.IsType<ProductPublishedIntegrationEvent>(publishedEvent.Payload);
        Assert.Equal(created.ProductId, publishedPayload.ProductId);
        Assert.Equal(storeId, publishedPayload.StoreId);
        PublishedVariantItem variantItem = Assert.Single(publishedPayload.Variants);
        Assert.Equal("NT-PHN-BLK-128", variantItem.Sku);

        // Edit published product -> ProductChanged
        host.TimeProvider.Advance(TimeSpan.FromSeconds(5));
        UpdateProductRequest editPublished = new(
            categoryId,
            "هاتف ذكي نيل محدث",
            "Nile Smartphone Updated",
            "nile-phone-1",
            "وصف محدث",
            "Updated description",
            "NileTech",
            new Dictionary<string, string> { ["color"] = "Black", ["warranty_months"] = "24" },
            Variants: null);

        using (HttpRequestMessage editReq = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Put, $"/api/v1/catalog/products/{created.ProductId:D}", vendorId, editPublished, roles: "VendorOwner"))
        using (HttpResponseMessage editResp = await host.Client.SendAsync(editReq, ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, editResp.StatusCode);
        }

        // Unpublish as store member -> ProductUnpublished
        host.TimeProvider.Advance(TimeSpan.FromSeconds(5));
        using (HttpRequestMessage unpublishReq = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/catalog/products/{created.ProductId:D}/unpublish",
            vendorId,
            new UnpublishProductRequest("Seasonal item discontinued."),
            roles: "VendorOwner"))
        using (HttpResponseMessage unpublishResp = await host.Client.SendAsync(unpublishReq, ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, unpublishResp.StatusCode);
        }

        Product? unpublished = await host.Products.GetByIdAsync(ProductId.From(created.ProductId), ct);
        Assert.NotNull(unpublished);
        Assert.Equal(ProductStatus.Unpublished, unpublished.Status);

        CapturedOutboxEvent submittedEvent = Assert.Single(host.Outbox.Events, e => e.EventType == CatalogEventTypes.ProductSubmitted);
        CapturedOutboxEvent changedEvent = Assert.Single(host.Outbox.Events, e => e.EventType == CatalogEventTypes.ProductChanged);
        CapturedOutboxEvent unpublishedEvent = Assert.Single(host.Outbox.Events, e => e.EventType == CatalogEventTypes.ProductUnpublished);

        Assert.True(submittedEvent.AggregateVersion < publishedEvent.AggregateVersion);
        Assert.True(publishedEvent.AggregateVersion < changedEvent.AggregateVersion);
        Assert.True(changedEvent.AggregateVersion < unpublishedEvent.AggregateVersion);

        ProductUnpublishedIntegrationEvent unpubPayload = Assert.IsType<ProductUnpublishedIntegrationEvent>(unpublishedEvent.Payload);
        Assert.Equal("Seasonal item discontinued.", unpubPayload.Reason);
        Assert.Single(unpubPayload.VariantIds);
    }

    [Fact]
    public async Task RejectProduct_BlankReasonReturns400_ValidReasonEmitsProductRejected()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using CatalogEndpointTestHost host = await CatalogEndpointTestHost.CreateAsync(cancellationToken: ct);

        Guid adminId = Guid.CreateVersion7();
        Guid moderatorId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();
        host.VendorsApi.SeedStore(storeId, isActive: true, vendorId);

        Guid categoryId = await ProductDraftAndSubmitTests.SeedElectronicsCategoryAsync(host, adminId, ct);
        ProductSummaryDto created = await ProductDraftAndSubmitTests.CreateValidDraftAsync(
            host, storeId, categoryId, vendorId, "nile-phone-reject", ct);

        using (HttpRequestMessage submitReq = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post, $"/api/v1/catalog/products/{created.ProductId:D}/submit", vendorId, roles: "VendorOwner"))
        using (HttpResponseMessage submitResp = await host.Client.SendAsync(submitReq, ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, submitResp.StatusCode);
        }

        // Blank rejection reason -> 400 BadRequest
        using (HttpRequestMessage blankReq = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/catalog/products/{created.ProductId:D}/reject",
            moderatorId,
            new RejectProductRequest("   "),
            roles: "Moderator"))
        using (HttpResponseMessage blankResp = await host.Client.SendAsync(blankReq, ct))
        {
            Assert.Equal(HttpStatusCode.BadRequest, blankResp.StatusCode);
        }

        // Valid rejection reason -> 204 + ProductRejected outbox event
        host.TimeProvider.Advance(TimeSpan.FromSeconds(5));
        using (HttpRequestMessage rejectReq = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/catalog/products/{created.ProductId:D}/reject",
            moderatorId,
            new RejectProductRequest("Product images do not match description."),
            roles: "Moderator"))
        using (HttpResponseMessage rejectResp = await host.Client.SendAsync(rejectReq, ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, rejectResp.StatusCode);
        }

        Product? rejected = await host.Products.GetByIdAsync(ProductId.From(created.ProductId), ct);
        Assert.NotNull(rejected);
        Assert.Equal(ProductStatus.Rejected, rejected.Status);
        Assert.Equal("Product images do not match description.", rejected.RejectionReason);

        CapturedOutboxEvent rejectedEvent = Assert.Single(host.Outbox.Events, e => e.EventType == CatalogEventTypes.ProductRejected);
        ProductRejectedIntegrationEvent payload = Assert.IsType<ProductRejectedIntegrationEvent>(rejectedEvent.Payload);
        Assert.Equal(moderatorId, payload.ReviewerUserId);
        Assert.Equal("Product images do not match description.", payload.Reason);
    }

    [Fact]
    public async Task ModerationAndUnpublish_EnforceRoleAndStoreMembershipAuthorization()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using CatalogEndpointTestHost host = await CatalogEndpointTestHost.CreateAsync(cancellationToken: ct);

        Guid adminId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();
        Guid outsiderId = Guid.CreateVersion7();
        host.VendorsApi.SeedStore(storeId, isActive: true, vendorId);

        Guid categoryId = await ProductDraftAndSubmitTests.SeedElectronicsCategoryAsync(host, adminId, ct);
        ProductSummaryDto created = await ProductDraftAndSubmitTests.CreateValidDraftAsync(
            host, storeId, categoryId, vendorId, "nile-phone-authz", ct);

        using (HttpRequestMessage submitReq = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post, $"/api/v1/catalog/products/{created.ProductId:D}/submit", vendorId, roles: "VendorOwner"))
        using (HttpResponseMessage submitResp = await host.Client.SendAsync(submitReq, ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, submitResp.StatusCode);
        }

        // Non-moderator cannot approve or reject -> 403 Forbidden.
        using (HttpRequestMessage vendorApprove = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post, $"/api/v1/catalog/products/{created.ProductId:D}/approve", vendorId, roles: "VendorOwner"))
        using (HttpResponseMessage vendorApproveResp = await host.Client.SendAsync(vendorApprove, ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, vendorApproveResp.StatusCode);
        }

        using (HttpRequestMessage buyerReject = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/catalog/products/{created.ProductId:D}/reject",
            outsiderId,
            new RejectProductRequest("Not allowed"),
            roles: "Buyer"))
        using (HttpResponseMessage buyerRejectResp = await host.Client.SendAsync(buyerReject, ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, buyerRejectResp.StatusCode);
        }

        // Admin approves product.
        host.TimeProvider.Advance(TimeSpan.FromSeconds(5));
        using (HttpRequestMessage adminApprove = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post, $"/api/v1/catalog/products/{created.ProductId:D}/approve", adminId, roles: "Admin"))
        using (HttpResponseMessage adminApproveResp = await host.Client.SendAsync(adminApprove, ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, adminApproveResp.StatusCode);
        }

        // Blank unpublish reason -> 400 BadRequest.
        using (HttpRequestMessage blankUnpublish = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/catalog/products/{created.ProductId:D}/unpublish",
            vendorId,
            new UnpublishProductRequest("   "),
            roles: "VendorOwner"))
        using (HttpResponseMessage blankUnpublishResp = await host.Client.SendAsync(blankUnpublish, ct))
        {
            Assert.Equal(HttpStatusCode.BadRequest, blankUnpublishResp.StatusCode);
        }

        // Non-member cannot unpublish another store's product -> 403 Forbidden.
        using (HttpRequestMessage outsiderUnpublish = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/catalog/products/{created.ProductId:D}/unpublish",
            outsiderId,
            new UnpublishProductRequest("Trying to unpublish competitor product"),
            roles: "VendorOwner"))
        using (HttpResponseMessage outsiderUnpublishResp = await host.Client.SendAsync(outsiderUnpublish, ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, outsiderUnpublishResp.StatusCode);
        }

        // Moderator/Admin can unpublish any published product -> 204 NoContent.
        host.TimeProvider.Advance(TimeSpan.FromSeconds(5));
        using (HttpRequestMessage adminUnpublish = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/catalog/products/{created.ProductId:D}/unpublish",
            adminId,
            new UnpublishProductRequest("Policy violation takedown."),
            roles: "Admin"))
        using (HttpResponseMessage adminUnpublishResp = await host.Client.SendAsync(adminUnpublish, ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, adminUnpublishResp.StatusCode);
        }
    }
}
