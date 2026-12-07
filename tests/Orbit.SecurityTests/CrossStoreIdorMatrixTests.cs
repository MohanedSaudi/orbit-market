using System.Net;

namespace Orbit.SecurityTests;

public sealed class CrossStoreIdorMatrixTests
{
    public static TheoryData<string, string, string?> CrossStoreVendorEndpoints() => new()
    {
        { "GET", "/api/v1/vendors/stores/{storeB}", null },
        { "PUT", "/api/v1/vendors/stores/{storeB}/profile", "{\"name\":\"Hijacked\",\"nameAr\":\"مخترق\",\"returnPolicy\":\"none\",\"shippingPolicy\":\"none\",\"supportEmail\":\"a@b.eg\",\"supportPhone\":\"+201000000000\"}" },
        { "POST", "/api/v1/vendors/stores/{storeB}/staff/invitations", "{\"email\":\"attacker@orbit.eg\",\"invitedUserId\":\"01950000-0000-7000-8000-000000000099\",\"role\":\"Staff\"}" },
        { "DELETE", "/api/v1/vendors/stores/{storeB}/staff/01950000-0000-7000-8000-000000000098", null },
        { "GET", "/api/v1/catalog/stores/{storeB}/products", null },
        { "POST", "/api/v1/catalog/stores/{storeB}/products", "{\"categoryId\":\"01950000-0000-7000-8000-000000000010\",\"titleAr\":\"منتج\",\"titleEn\":\"Item\",\"slug\":\"item-1\"}" },
        { "GET", "/api/v1/ordering/stores/{storeB}/pick-list", null },
        { "PUT", "/api/v1/payments/vendors/{storeB}/bank-details", "{\"accountHolderName\":\"Evil\",\"bankName\":\"CIB\",\"iban\":\"EG380019000500000000263180002\",\"swiftBic\":\"CIBEEGCX\",\"currencyCode\":\"EGP\"}" },
        { "GET", "/api/v1/fulfillment/stores/{storeB}/shipments", null },
        { "GET", "/api/v1/reporting/vendors/{storeB}/dashboard", null },
    };

    public static TheoryData<string, string, string?> PrivilegedEndpointsForbiddenForVendors() => new()
    {
        { "GET", "/api/v1/payments/payouts/export?currency=EGP", null },
        { "GET", "/api/v1/payments/ledger/trial-balance?currency=EGP", null },
        { "GET", "/api/v1/payments/reconciliation", null },
        { "GET", "/api/v1/reporting/admin/dashboard", null },
        { "GET", "/api/v1/reporting/finance/trial-balance", null },
        { "POST", "/api/v1/reporting/projections/rebuild", "{\"projectionName\":\"VendorDailySales\"}" },
        { "POST", "/api/v1/identity/users/01950000-0000-7000-8000-000000000077/suspend", "{\"reason\":\"test\"}" },
        { "GET", "/api/v1/identity/security-events", null },
    };

    [Theory]
    [MemberData(nameof(CrossStoreVendorEndpoints))]
    public async Task VendorOfStoreA_AccessingStoreBEndpoint_Returns403Forbidden(
        string method,
        string routeTemplate,
        string? jsonBody)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        Guid storeA = Guid.CreateVersion7();
        Guid storeB = Guid.CreateVersion7();
        Guid vendorAUserId = Guid.CreateVersion7();
        Guid vendorBUserId = Guid.CreateVersion7();

        await using SecurityApiHost host = await SecurityApiHost.CreateAsync(now, cancellationToken: ct);
        host.VendorsApi.AddMembership(storeA, vendorAUserId);
        host.VendorsApi.AddMembership(storeB, vendorBUserId);

        string path = routeTemplate.Replace("{storeB}", storeB.ToString("D"), StringComparison.Ordinal);
        using HttpRequestMessage request = SecurityApiHost.CreateAuthenticatedRequest(
            new HttpMethod(method),
            path,
            vendorAUserId,
            roles: ["VendorOwner"],
            acr: "2",
            authTime: now.AddSeconds(-30),
            jsonBody: jsonBody);

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(PrivilegedEndpointsForbiddenForVendors))]
    public async Task VendorRole_AccessingAdminOrFinanceEndpoint_Returns403Forbidden(
        string method,
        string path,
        string? jsonBody)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        Guid vendorUserId = Guid.CreateVersion7();

        await using SecurityApiHost host = await SecurityApiHost.CreateAsync(now, cancellationToken: ct);

        using HttpRequestMessage request = SecurityApiHost.CreateAuthenticatedRequest(
            new HttpMethod(method),
            path,
            vendorUserId,
            roles: ["VendorOwner"],
            acr: "2",
            authTime: now.AddSeconds(-30),
            jsonBody: jsonBody);

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(CrossStoreVendorEndpoints))]
    public async Task UnauthenticatedCaller_AccessingStoreEndpoint_Returns401Unauthorized(
        string method,
        string routeTemplate,
        string? jsonBody)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid storeB = Guid.CreateVersion7();

        await using SecurityApiHost host = await SecurityApiHost.CreateAsync(cancellationToken: ct);

        string path = routeTemplate.Replace("{storeB}", storeB.ToString("D"), StringComparison.Ordinal);
        using HttpRequestMessage request = new(new HttpMethod(method), new Uri(path, UriKind.Relative));
        if (jsonBody is not null)
        {
            request.Content = new StringContent(jsonBody, System.Text.Encoding.UTF8, "application/json");
        }

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/v1/vendors/stores/{storeA}")]
    [InlineData("GET", "/api/v1/catalog/stores/{storeA}/products")]
    [InlineData("GET", "/api/v1/ordering/stores/{storeA}/pick-list")]
    [InlineData("GET", "/api/v1/reporting/vendors/{storeA}/dashboard")]
    public async Task VendorOfStoreA_AccessingOwnStoreEndpoint_PassesAuthorization(
        string method,
        string routeTemplate)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        Guid storeA = Guid.CreateVersion7();
        Guid vendorAUserId = Guid.CreateVersion7();

        await using SecurityApiHost host = await SecurityApiHost.CreateAsync(now, useStubDispatcher: true, cancellationToken: ct);
        host.VendorsApi.AddMembership(storeA, vendorAUserId);

        string path = routeTemplate.Replace("{storeA}", storeA.ToString("D"), StringComparison.Ordinal);
        using HttpRequestMessage request = SecurityApiHost.CreateAuthenticatedRequest(
            new HttpMethod(method),
            path,
            vendorAUserId,
            roles: ["VendorOwner"],
            acr: "2",
            authTime: now.AddSeconds(-30));

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);

        Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
