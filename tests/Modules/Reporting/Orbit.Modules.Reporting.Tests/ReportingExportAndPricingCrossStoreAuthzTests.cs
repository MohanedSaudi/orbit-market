using System.Security.Claims;
using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.Modules.Reporting.Exports;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Reporting.Tests;

public sealed class ReportingExportAndPricingCrossStoreAuthzTests
{
    [Fact]
    public async Task ExportReport_EnforcesDatasetRolesAndStoreMembership_AndAuthorizedDownloadEndpoint()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
        Guid storeA = Guid.CreateVersion7(now);
        Guid storeB = Guid.CreateVersion7(now);
        Guid vendorA = Guid.CreateVersion7(now);
        Guid financeUser = Guid.CreateVersion7(now);
        Guid adminUser = Guid.CreateVersion7(now);

        StubVendorsApi vendorsApi = new();
        vendorsApi.AddMember(storeA, vendorA);

        InMemoryExportArtifactStore artifactStore = new();
        RecordingScheduler scheduler = new();

        Guid storeBExportId = Guid.CreateVersion7(now);
        Guid storeAExportId = Guid.CreateVersion7(now);
        Guid adminExportId = Guid.CreateVersion7(now);

        await artifactStore.SaveAsync(
            new ExportArtifact(storeBExportId, "vendor-b.csv", "text/csv", Encoding.UTF8.GetBytes("b"), now, ReportExportDataset.VendorSales, storeB),
            ct);
        await artifactStore.SaveAsync(
            new ExportArtifact(storeAExportId, "vendor-a.csv", "text/csv", Encoding.UTF8.GetBytes("a-sales"), now, ReportExportDataset.VendorSales, storeA),
            ct);
        await artifactStore.SaveAsync(
            new ExportArtifact(adminExportId, "gmv.csv", "text/csv", Encoding.UTF8.GetBytes("gmv"), now, ReportExportDataset.AdminGmv, null),
            ct);

        await using WebApplication app = BuildReportingApp(now, vendorsApi, artifactStore, scheduler);

        // 1. Vendor A requesting Vendor B's vendor_sales -> 403 Forbidden (spoofed isAdmin in JSON body ignored).
        (int crossStoreStatus, string crossStoreBody) = await InvokePostAsync(app, vendorA, "VendorOwner", "vendor_sales", storeB);
        Assert.True(crossStoreStatus == StatusCodes.Status403Forbidden, $"Expected 403 but got {crossStoreStatus}: {crossStoreBody}");

        // 2. Vendor A requesting admin_gmv or finance_trial_balance -> 403 Forbidden.
        Assert.Equal(StatusCodes.Status403Forbidden,
            (await InvokePostAsync(app, vendorA, "VendorOwner", "admin_gmv", null)).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden,
            (await InvokePostAsync(app, vendorA, "VendorOwner", "finance_trial_balance", null)).StatusCode);

        // 3. Vendor A requesting platform-wide promo_redemptions without storeId -> 403 Forbidden.
        Assert.Equal(StatusCodes.Status403Forbidden,
            (await InvokePostAsync(app, vendorA, "VendorOwner", "promo_redemptions", null)).StatusCode);

        // 4. Vendor A requesting own store's vendor_sales -> 202 Accepted.
        Assert.Equal(StatusCodes.Status202Accepted,
            (await InvokePostAsync(app, vendorA, "VendorOwner", "vendor_sales", storeA)).StatusCode);

        // 5. Finance requesting finance_trial_balance -> 202 Accepted.
        Assert.Equal(StatusCodes.Status202Accepted,
            (await InvokePostAsync(app, financeUser, "Finance", "finance_trial_balance", null)).StatusCode);

        // 6. Admin requesting admin_gmv -> 202 Accepted.
        Assert.Equal(StatusCodes.Status202Accepted,
            (await InvokePostAsync(app, adminUser, "Admin", "admin_gmv", null)).StatusCode);

        // 7. Download endpoint: Vendor A blocked from Vendor B & admin exports (403), allowed own export (200).
        Assert.Equal(StatusCodes.Status403Forbidden,
            (await InvokeDownloadAsync(app, vendorA, "VendorOwner", storeBExportId)).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden,
            (await InvokeDownloadAsync(app, vendorA, "VendorOwner", adminExportId)).StatusCode);

        (int ownStatus, string? ownContentType, string ownBody) = await InvokeDownloadAsync(app, vendorA, "VendorOwner", storeAExportId);
        Assert.Equal(StatusCodes.Status200OK, ownStatus);
        Assert.Equal("text/csv", ownContentType);
        Assert.Equal("a-sales", ownBody);

        Assert.Equal(StatusCodes.Status200OK,
            (await InvokeDownloadAsync(app, adminUser, "Admin", adminExportId)).StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound,
            (await InvokeDownloadAsync(app, adminUser, "Admin", Guid.CreateVersion7(now))).StatusCode);
    }

    private static async Task<(int StatusCode, string Body)> InvokePostAsync(
        WebApplication app,
        Guid userId,
        string role,
        string dataset,
        Guid? storeId)
    {
        RouteEndpoint endpoint = FindEndpoint(app, "/api/v1/reporting/exports", "POST");
        string json = JsonSerializer.Serialize(new
        {
            dataset,
            format = "csv",
            fromDate = "2026-12-01",
            toDate = "2026-12-27",
            storeId,
            currencyCode = "EGP",
            isAdmin = true,
        });

        using IServiceScope scope = app.Services.CreateScope();
        await using MemoryStream reqStream = new(Encoding.UTF8.GetBytes(json));
        await using MemoryStream respStream = new();
        DefaultHttpContext ctx = CreateContext(scope.ServiceProvider, "POST", "/api/v1/reporting/exports", userId, role, respStream);
        ctx.Features.Set<IHttpRequestBodyDetectionFeature>(new AlwaysHasBodyFeature());
        ctx.Request.ContentType = "application/json";
        ctx.Request.Body = reqStream;
        ctx.Request.ContentLength = reqStream.Length;

        await endpoint.RequestDelegate!(ctx);
        respStream.Position = 0;
        using StreamReader reader = new(respStream);
        return (ctx.Response.StatusCode, await reader.ReadToEndAsync());
    }

    private static async Task<(int StatusCode, string? ContentType, string Body)> InvokeDownloadAsync(
        WebApplication app,
        Guid userId,
        string role,
        Guid exportId)
    {
        RouteEndpoint endpoint = FindEndpoint(app, "/api/v1/reporting/exports/{exportId:guid}", "GET");
        using IServiceScope scope = app.Services.CreateScope();
        await using MemoryStream respStream = new();
        DefaultHttpContext ctx = CreateContext(scope.ServiceProvider, "GET", $"/api/v1/reporting/exports/{exportId:D}", userId, role, respStream);
        ctx.Request.RouteValues["exportId"] = exportId.ToString("D");

        await endpoint.RequestDelegate!(ctx);
        respStream.Position = 0;
        using StreamReader reader = new(respStream);
        return (ctx.Response.StatusCode, ctx.Response.ContentType, await reader.ReadToEndAsync());
    }

    private static DefaultHttpContext CreateContext(
        IServiceProvider sp,
        string method,
        string path,
        Guid userId,
        string role,
        Stream responseBody)
    {
        DefaultHttpContext ctx = new() { RequestServices = sp, Response = { Body = responseBody } };
        ctx.Request.Method = method;
        ctx.Request.Path = path;
        ctx.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("user_id", userId.ToString("D")), new Claim("sub", userId.ToString("D")), new Claim(ClaimTypes.Role, role)],
            "Test"));
        return ctx;
    }

    private static RouteEndpoint FindEndpoint(WebApplication app, string pattern, string method) =>
        ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(static ds => ds.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == pattern &&
                         e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains(method) == true);

    private static WebApplication BuildReportingApp(
        DateTimeOffset now,
        IVendorsApi vendorsApi,
        IExportArtifactStore artifactStore,
        IReportExportScheduler scheduler)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
        builder.Services.AddSingleton<TimeProvider>(new FakeTimeProvider(now));
        builder.Services.AddSingleton(vendorsApi);
        builder.Services.AddSingleton(artifactStore);
        builder.Services.AddSingleton(scheduler);
        builder.Services.AddScoped<IUnitOfWork, NoOpUnitOfWork>();
        builder.Services.AddOrbitDispatcher(o => o.RegisterServicesFromAssemblyContaining<ExportJob>());
        builder.Services.AddReportingAuthorization();
        WebApplication app = builder.Build();
        app.MapReportingEndpoints();
        return app;
    }

    private sealed class AlwaysHasBodyFeature : IHttpRequestBodyDetectionFeature
    {
        public bool CanHaveBody => true;
    }

    private sealed class NoOpUnitOfWork : IUnitOfWork
    {
        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IUnitOfWorkTransaction>(new NoOpTx());

        private sealed class NoOpTx : IUnitOfWorkTransaction
        {
            public Task CommitAsync(CancellationToken cancellationToken) => Task.CompletedTask;
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class StubVendorsApi : IVendorsApi
    {
        private readonly HashSet<(Guid StoreId, Guid UserId)> _members = [];
        public void AddMember(Guid storeId, Guid userId) => _members.Add((storeId, userId));
        public Task<StoreDto?> GetStoreAsync(Guid storeId, CancellationToken ct) => Task.FromResult<StoreDto?>(null);
        public Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken ct) =>
            Task.FromResult(_members.Contains((storeId, userId)));
    }

    private sealed class RecordingScheduler : IReportExportScheduler
    {
        public Task<string> ScheduleAsync(ExportJobRequest request, CancellationToken ct) =>
            Task.FromResult($"job-{request.ExportId:N}");
    }
}
