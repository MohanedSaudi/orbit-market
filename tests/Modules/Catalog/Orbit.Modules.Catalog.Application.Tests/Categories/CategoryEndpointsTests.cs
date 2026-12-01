using System.Net;
using System.Net.Http.Json;

using Orbit.Modules.Catalog.Application.Categories.GetCategoryTree;
using Orbit.Modules.Catalog.Application.Tests.TestDoubles;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Catalog.Domain.Categories;
using Orbit.Modules.Catalog.Presentation.Categories;

namespace Orbit.Modules.Catalog.Application.Tests.Categories;

public sealed class CategoryEndpointsTests
{
    [Fact]
    public async Task CreateCategory_AsAdmin_CreatesHierarchy_AndPublicCategoryTreeReturnsNestedTree()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using CatalogEndpointTestHost host = await CatalogEndpointTestHost.CreateAsync(cancellationToken: ct);
        Guid adminId = Guid.CreateVersion7();

        CreateCategoryRequest rootRequest = new(
            NameAr: "إلكترونيات",
            NameEn: "Electronics",
            Slug: "electronics",
            ParentId: null,
            Attributes:
            [
                new AttributeDefinitionRequest("brand", "الماركة", "Brand", "Text", IsRequired: true, AllowedValues: null),
            ]);

        using HttpRequestMessage rootHttpReq = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post,
            "/api/v1/catalog/categories",
            adminId,
            rootRequest,
            roles: "Admin");
        using HttpResponseMessage rootResp = await host.Client.SendAsync(rootHttpReq, ct);

        Assert.Equal(HttpStatusCode.Created, rootResp.StatusCode);
        CategoryDto? rootDto = await rootResp.Content.ReadFromJsonAsync<CategoryDto>(cancellationToken: ct);
        Assert.NotNull(rootDto);
        Assert.Equal("electronics", rootDto.Slug);
        Assert.Single(rootDto.AttributeTemplate.Definitions);

        CreateCategoryRequest childRequest = new(
            NameAr: "هواتف ذكية",
            NameEn: "Smartphones",
            Slug: "smartphones",
            ParentId: rootDto.Id,
            Attributes:
            [
                new AttributeDefinitionRequest("storage_gb", "التخزين", "Storage (GB)", "Number", IsRequired: true, AllowedValues: null),
                new AttributeDefinitionRequest("color", "اللون", "Color", "Select", IsRequired: true, AllowedValues: ["Black", "Silver"]),
            ]);

        using HttpRequestMessage childHttpReq = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post,
            "/api/v1/catalog/categories",
            adminId,
            childRequest,
            roles: "Admin");
        using HttpResponseMessage childResp = await host.Client.SendAsync(childHttpReq, ct);
        Assert.Equal(HttpStatusCode.Created, childResp.StatusCode);
        CategoryDto? childDto = await childResp.Content.ReadFromJsonAsync<CategoryDto>(cancellationToken: ct);
        Assert.NotNull(childDto);
        Assert.Equal(rootDto.Id, childDto.ParentId);

        // Unauthenticated caller must be able to read the public category tree.
        using HttpRequestMessage treeReq = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Get,
            "/api/v1/catalog/categories/tree");
        using HttpResponseMessage treeResp = await host.Client.SendAsync(treeReq, ct);

        Assert.Equal(HttpStatusCode.OK, treeResp.StatusCode);
        GetCategoryTreeResponse? tree = await treeResp.Content.ReadFromJsonAsync<GetCategoryTreeResponse>(cancellationToken: ct);
        Assert.NotNull(tree);
        CategoryTreeNodeDto rootNode = Assert.Single(tree.Categories);
        Assert.Equal(rootDto.Id, rootNode.Id);
        Assert.Equal("إلكترونيات", rootNode.Name.Ar);
        CategoryTreeNodeDto childNode = Assert.Single(rootNode.Children);
        Assert.Equal(childDto.Id, childNode.Id);
        Assert.Equal(2, childNode.AttributeTemplate.Definitions.Count);
    }

    [Fact]
    public async Task CreateCategory_DuplicateSlug_Returns409Conflict()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using CatalogEndpointTestHost host = await CatalogEndpointTestHost.CreateAsync(cancellationToken: ct);
        Guid adminId = Guid.CreateVersion7();

        CreateCategoryRequest request = new("ملابس", "Apparel", "apparel", null, null);

        using HttpRequestMessage firstReq = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post, "/api/v1/catalog/categories", adminId, request, roles: "Admin");
        using HttpResponseMessage firstResp = await host.Client.SendAsync(firstReq, ct);
        Assert.Equal(HttpStatusCode.Created, firstResp.StatusCode);

        using HttpRequestMessage dupReq = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post, "/api/v1/catalog/categories", adminId, request, roles: "Admin");
        using HttpResponseMessage dupResp = await host.Client.SendAsync(dupReq, ct);
        Assert.Equal(HttpStatusCode.Conflict, dupResp.StatusCode);
    }

    [Fact]
    public async Task UpdateAttributeTemplate_AsAdmin_ReplacesDefinitions_AndNonAdminIsForbidden()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using CatalogEndpointTestHost host = await CatalogEndpointTestHost.CreateAsync(cancellationToken: ct);
        Guid adminId = Guid.CreateVersion7();
        Guid vendorId = Guid.CreateVersion7();

        // Non-admin cannot create a category.
        using HttpRequestMessage forbiddenCreate = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post,
            "/api/v1/catalog/categories",
            vendorId,
            new CreateCategoryRequest("أجهزة", "Devices", "devices", null, null),
            roles: "VendorOwner");
        using HttpResponseMessage forbiddenCreateResp = await host.Client.SendAsync(forbiddenCreate, ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenCreateResp.StatusCode);

        // Admin creates category.
        using HttpRequestMessage createReq = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Post,
            "/api/v1/catalog/categories",
            adminId,
            new CreateCategoryRequest("أجهزة", "Devices", "devices", null, null),
            roles: "Admin");
        using HttpResponseMessage createResp = await host.Client.SendAsync(createReq, ct);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        CategoryDto? created = await createResp.Content.ReadFromJsonAsync<CategoryDto>(cancellationToken: ct);
        Assert.NotNull(created);

        UpdateAttributeTemplateRequest templateRequest = new(
        [
            new AttributeDefinitionRequest("warranty_months", "الضمان", "Warranty (Months)", "Number", IsRequired: true, AllowedValues: null),
            new AttributeDefinitionRequest("condition", "الحالة", "Condition", "Select", IsRequired: true, AllowedValues: ["New", "Refurbished"]),
        ]);

        // Non-admin cannot update template.
        using HttpRequestMessage forbiddenUpdate = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Put,
            $"/api/v1/catalog/categories/{created.Id:D}/attribute-template",
            vendorId,
            templateRequest,
            roles: "VendorOwner");
        using HttpResponseMessage forbiddenUpdateResp = await host.Client.SendAsync(forbiddenUpdate, ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenUpdateResp.StatusCode);

        // Admin updates template.
        using HttpRequestMessage updateReq = CatalogEndpointTestHost.CreateRequest(
            HttpMethod.Put,
            $"/api/v1/catalog/categories/{created.Id:D}/attribute-template",
            adminId,
            templateRequest,
            roles: "Admin");
        using HttpResponseMessage updateResp = await host.Client.SendAsync(updateReq, ct);
        Assert.Equal(HttpStatusCode.NoContent, updateResp.StatusCode);

        Category? persisted = await host.Categories.GetByIdAsync(CategoryId.From(created.Id), ct);
        Assert.NotNull(persisted);
        Assert.Equal(2, persisted.AttributeTemplate.Definitions.Count);
        Assert.Contains(persisted.AttributeTemplate.Definitions, d => d.Key == "warranty_months" && d.IsRequired);
        Assert.Contains(persisted.AttributeTemplate.Definitions, d => d.Key == "condition" && d.DataType == AttributeDataType.Select);
    }
}
