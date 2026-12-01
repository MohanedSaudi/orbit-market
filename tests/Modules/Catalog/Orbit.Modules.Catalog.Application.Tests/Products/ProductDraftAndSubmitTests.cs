using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Orbit.Modules.Catalog.Application.Products.GetProduct;
using Orbit.Modules.Catalog.Application.Products.ListVendorProducts;
using Orbit.Modules.Catalog.Application.Tests.TestDoubles;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Catalog.Domain.Products;
using Orbit.Modules.Catalog.Presentation.Categories;
using Orbit.Modules.Catalog.Presentation.Products;

namespace Orbit.Modules.Catalog.Application.Tests.Products;

public sealed class ProductDraftAndSubmitTests
{
    [Fact]
    public async Task CreateAndUpdateDraft_ChecksActiveStoreAndMembership_AndReadsBackViaGetAndList()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using CatalogEndpointTestHost host = await CatalogEndpointTestHost.CreateAsync(cancellationToken: ct);

        Guid adminId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid vendorMemberId = Guid.CreateVersion7();
        Guid outsiderId = Guid.CreateVersion7();
        host.VendorsApi.SeedStore(storeId, isActive: true, vendorMemberId);

        Guid categoryId = await SeedElectronicsCategoryAsync(host, adminId, ct);

        // Non-member cannot create a draft for another store.
        CreateProductDraftRequest draftRequest = new(
            CategoryId: categoryId,
            TitleAr: "سماعة لاسلكية",
            TitleEn: "Wireless Headphones",
            Slug: "wireless-headphones",
            DescriptionAr: "صوت نقي",
            DescriptionEn: "Clear sound",
            Brand: "NileAudio",
            Attributes: new Dictionary<string, string> { ["color"] = "Black" },
            Variants:
            [
                new ProductVariantRequest("NA-HP-BLK", "أسود", "Black", new Dictionary<string, string> { ["color"] = "Black" }),
            ]);

        using HttpRequestMessage outsiderCreate = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/catalog/stores/{storeId:D}/products",
            outsiderId,
            draftRequest,
            roles: "VendorOwner");
        using HttpResponseMessage outsiderCreateResp = await host.Client.SendAsync(outsiderCreate, ct);
        Assert.Equal(HttpStatusCode.Forbidden, outsiderCreateResp.StatusCode);

        // Member of active store creates draft.
        using HttpRequestMessage createReq = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/catalog/stores/{storeId:D}/products",
            vendorMemberId,
            draftRequest,
            roles: "VendorOwner");
        using HttpResponseMessage createResp = await host.Client.SendAsync(createReq, ct);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        Assert.True(host.VendorsApi.IsStoreActiveCallCount >= 1);
        Assert.True(host.VendorsApi.IsStoreMemberCallCount >= 1);

        ProductSummaryDto? created = await createResp.Content.ReadFromJsonAsync<ProductSummaryDto>(cancellationToken: ct);
        Assert.NotNull(created);
        Assert.Equal("Draft", created.Status);
        VariantSummaryDto variant = Assert.Single(created.Variants);
        Assert.Equal("NA-HP-BLK", variant.Sku);

        // Non-member cannot edit another store's product.
        UpdateProductRequest updateRequest = new(
            CategoryId: categoryId,
            TitleAr: "سماعة لاسلكية برو",
            TitleEn: "Wireless Headphones Pro",
            Slug: "wireless-headphones-pro",
            DescriptionAr: "إلغاء ضوضاء",
            DescriptionEn: "Noise cancelling",
            Brand: "NileAudio",
            Attributes: new Dictionary<string, string> { ["color"] = "Black", ["warranty_months"] = "12" },
            Variants:
            [
                new ProductVariantUpdateRequest(variant.VariantId, "NA-HP-PRO-BLK", "أسود برو", "Pro Black", null),
            ]);

        using HttpRequestMessage outsiderUpdate = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Put,
            $"/api/v1/catalog/products/{created.ProductId:D}",
            outsiderId,
            updateRequest,
            roles: "VendorOwner");
        using HttpResponseMessage outsiderUpdateResp = await host.Client.SendAsync(outsiderUpdate, ct);
        Assert.Equal(HttpStatusCode.Forbidden, outsiderUpdateResp.StatusCode);

        // Store member updates draft.
        using HttpRequestMessage memberUpdate = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Put,
            $"/api/v1/catalog/products/{created.ProductId:D}",
            vendorMemberId,
            updateRequest,
            roles: "VendorOwner");
        using HttpResponseMessage memberUpdateResp = await host.Client.SendAsync(memberUpdate, ct);
        Assert.Equal(HttpStatusCode.NoContent, memberUpdateResp.StatusCode);

        // GetProduct and ListVendorProducts reflect the update.
        using HttpRequestMessage getReq = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Get,
            $"/api/v1/catalog/products/{created.ProductId:D}",
            vendorMemberId,
            roles: "VendorOwner");
        using HttpResponseMessage getResp = await host.Client.SendAsync(getReq, ct);
        Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);
        GetProductResponse? fetched = await getResp.Content.ReadFromJsonAsync<GetProductResponse>(cancellationToken: ct);
        Assert.NotNull(fetched);
        Assert.Equal("Wireless Headphones Pro", fetched.Product.Title.En);
        Assert.Equal("NA-HP-PRO-BLK", Assert.Single(fetched.Product.Variants).Sku);

        using HttpRequestMessage listReq = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Get,
            $"/api/v1/catalog/stores/{storeId:D}/products?status=Draft&limit=10",
            vendorMemberId,
            roles: "VendorOwner");
        using HttpResponseMessage listResp = await host.Client.SendAsync(listReq, ct);
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
        ListVendorProductsResponse? list = await listResp.Content.ReadFromJsonAsync<ListVendorProductsResponse>(cancellationToken: ct);
        Assert.NotNull(list);
        Assert.Single(list.Items);
        Assert.False(list.HasMore);
    }

    [Fact]
    public async Task SuspendedStore_CannotCreateUpdateOrSubmitProductDraft()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using CatalogEndpointTestHost host = await CatalogEndpointTestHost.CreateAsync(cancellationToken: ct);

        Guid adminId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();
        host.VendorsApi.SeedStore(storeId, isActive: false, vendorId);

        Guid categoryId = await SeedElectronicsCategoryAsync(host, adminId, ct);

        CreateProductDraftRequest draftReq = new(
            categoryId, "منتج", "Product", "suspended-item", null, null, null,
            new Dictionary<string, string> { ["color"] = "Black", ["warranty_months"] = "12" },
            [new ProductVariantRequest("SKU-SUSP-1", "افتراضي", "Default", null)]);

        using HttpRequestMessage createHttp = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post, $"/api/v1/catalog/stores/{storeId:D}/products", vendorId, draftReq, roles: "VendorOwner");
        using HttpResponseMessage createResp = await host.Client.SendAsync(createHttp, ct);
        Assert.Equal(HttpStatusCode.Conflict, createResp.StatusCode);

        // Temporarily activate to create a draft, then suspend and verify submit is rejected.
        host.VendorsApi.SetStoreActive(storeId, true);
        using HttpRequestMessage activeCreate = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post, $"/api/v1/catalog/stores/{storeId:D}/products", vendorId, draftReq, roles: "VendorOwner");
        using HttpResponseMessage activeCreateResp = await host.Client.SendAsync(activeCreate, ct);
        Assert.Equal(HttpStatusCode.Created, activeCreateResp.StatusCode);
        ProductSummaryDto? created = await activeCreateResp.Content.ReadFromJsonAsync<ProductSummaryDto>(cancellationToken: ct);
        Assert.NotNull(created);

        host.VendorsApi.SetStoreActive(storeId, false);
        UpdateProductRequest suspendedUpdateReq = new(
            categoryId, "منتج محدث", "Updated Product", "suspended-item", null, null, null,
            new Dictionary<string, string> { ["color"] = "Black", ["warranty_months"] = "12" },
            Variants: null);
        using HttpRequestMessage updateHttp = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Put, $"/api/v1/catalog/products/{created.ProductId:D}", vendorId, suspendedUpdateReq, roles: "VendorOwner");
        using HttpResponseMessage updateResp = await host.Client.SendAsync(updateHttp, ct);
        Assert.Equal(HttpStatusCode.Conflict, updateResp.StatusCode);

        using HttpRequestMessage submitHttp = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post, $"/api/v1/catalog/products/{created.ProductId:D}/submit", vendorId, roles: "VendorOwner");
        using HttpResponseMessage submitResp = await host.Client.SendAsync(submitHttp, ct);
        Assert.Equal(HttpStatusCode.Conflict, submitResp.StatusCode);
    }

    [Fact]
    public async Task SubmitProduct_MissingMandatoryAttributes_Returns422ProblemDetailsListingEveryViolation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using CatalogEndpointTestHost host = await CatalogEndpointTestHost.CreateAsync(cancellationToken: ct);

        Guid adminId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();
        host.VendorsApi.SeedStore(storeId, isActive: true, vendorId);

        Guid categoryId = await SeedElectronicsCategoryAsync(host, adminId, ct);

        // Draft missing both mandatory attributes (color, warranty_months), Arabic title, and variants.
        CreateProductDraftRequest incompleteDraft = new(
            CategoryId: categoryId,
            TitleAr: string.Empty,
            TitleEn: "Incomplete Phone",
            Slug: "incomplete-phone",
            DescriptionAr: null,
            DescriptionEn: null,
            Brand: null,
            Attributes: null,
            Variants: null);

        using HttpRequestMessage createReq = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post, $"/api/v1/catalog/stores/{storeId:D}/products", vendorId, incompleteDraft, roles: "VendorOwner");
        using HttpResponseMessage createResp = await host.Client.SendAsync(createReq, ct);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        ProductSummaryDto? created = await createResp.Content.ReadFromJsonAsync<ProductSummaryDto>(cancellationToken: ct);
        Assert.NotNull(created);

        using HttpRequestMessage submitReq = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post, $"/api/v1/catalog/products/{created.ProductId:D}/submit", vendorId, roles: "VendorOwner");
        using HttpResponseMessage submitResp = await host.Client.SendAsync(submitReq, ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, submitResp.StatusCode);

        using JsonDocument doc = JsonDocument.Parse(await submitResp.Content.ReadAsStringAsync(ct));
        JsonElement root = doc.RootElement;
        Assert.Equal(422, root.GetProperty("status").GetInt32());
        Assert.Equal("Catalog.Product.SubmissionValidationFailed", root.GetProperty("code").GetString());
        JsonElement errors = root.GetProperty("errors");
        Assert.True(errors.TryGetProperty("title.ar", out _));
        Assert.True(errors.TryGetProperty("variants", out _));
        Assert.True(errors.TryGetProperty("attributes.color", out _));
        Assert.True(errors.TryGetProperty("attributes.warranty_months", out _));
    }

    [Fact]
    public async Task SubmitValidProduct_TransitionsToSubmitted_AndPublishesProductSubmittedToOutbox()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using CatalogEndpointTestHost host = await CatalogEndpointTestHost.CreateAsync(cancellationToken: ct);

        Guid adminId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();
        host.VendorsApi.SeedStore(storeId, isActive: true, vendorId);

        Guid categoryId = await SeedElectronicsCategoryAsync(host, adminId, ct);
        ProductSummaryDto created = await CreateValidDraftAsync(host, storeId, categoryId, vendorId, "valid-phone", ct);

        using HttpRequestMessage submitReq = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post, $"/api/v1/catalog/products/{created.ProductId:D}/submit", vendorId, roles: "VendorOwner");
        using HttpResponseMessage submitResp = await host.Client.SendAsync(submitReq, ct);
        Assert.Equal(HttpStatusCode.NoContent, submitResp.StatusCode);

        Product? product = await host.Products.GetByIdAsync(ProductId.From(created.ProductId), ct);
        Assert.NotNull(product);
        Assert.Equal(ProductStatus.Submitted, product.Status);

        CapturedOutboxEvent outboxEvent = Assert.Single(host.Outbox.Events, e => e.EventType == CatalogEventTypes.ProductSubmitted);
        Assert.Equal(created.ProductId.ToString("D"), outboxEvent.AggregateId);
        Assert.True(outboxEvent.AggregateVersion > 0);
        ProductSubmittedIntegrationEvent payload = Assert.IsType<ProductSubmittedIntegrationEvent>(outboxEvent.Payload);
        Assert.Equal(created.ProductId, payload.ProductId);
        Assert.Equal(storeId, payload.StoreId);
    }

    internal static async Task<Guid> SeedElectronicsCategoryAsync(
        CatalogEndpointTestHost host,
        Guid adminId,
        CancellationToken ct)
    {
        CreateCategoryRequest request = new(
            NameAr: "إلكترونيات",
            NameEn: "Electronics",
            Slug: "electronics",
            ParentId: null,
            Attributes:
            [
                new AttributeDefinitionRequest("color", "اللون", "Color", "Select", IsRequired: true, AllowedValues: ["Black", "Silver"]),
                new AttributeDefinitionRequest("warranty_months", "الضمان", "Warranty (Months)", "Number", IsRequired: true, AllowedValues: null),
            ]);

        using HttpRequestMessage req = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post, "/api/v1/catalog/categories", adminId, request, roles: "Admin");
        using HttpResponseMessage resp = await host.Client.SendAsync(req, ct);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        CategoryDto? dto = await resp.Content.ReadFromJsonAsync<CategoryDto>(cancellationToken: ct);
        Assert.NotNull(dto);
        return dto.Id;
    }

    internal static async Task<ProductSummaryDto> CreateValidDraftAsync(
        CatalogEndpointTestHost host,
        Guid storeId,
        Guid categoryId,
        Guid vendorId,
        string slug,
        CancellationToken ct)
    {
        CreateProductDraftRequest request = new(
            CategoryId: categoryId,
            TitleAr: "هاتف ذكي نيل",
            TitleEn: "Nile Smartphone",
            Slug: slug,
            DescriptionAr: "هاتف ذكي ممتاز",
            DescriptionEn: "Great smartphone",
            Brand: "NileTech",
            Attributes: new Dictionary<string, string>
            {
                ["color"] = "Black",
                ["warranty_months"] = "24",
            },
            Variants:
            [
                new ProductVariantRequest("NT-PHN-BLK-128", "أسود 128 جيجا", "Black 128GB", new Dictionary<string, string> { ["color"] = "Black" }),
            ]);

        using HttpRequestMessage req = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post, $"/api/v1/catalog/stores/{storeId:D}/products", vendorId, request, roles: "VendorOwner");
        using HttpResponseMessage resp = await host.Client.SendAsync(req, ct);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        ProductSummaryDto? dto = await resp.Content.ReadFromJsonAsync<ProductSummaryDto>(cancellationToken: ct);
        Assert.NotNull(dto);
        return dto;
    }
}
